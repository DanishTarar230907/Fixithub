using FixItHub.Application;
using FixItHub.Domain;
using Microsoft.AspNetCore.Identity;

namespace FixItHub.Infrastructure;

public sealed class CategoryService(ICategoryRepository categories, IUnitOfWork unitOfWork) : ICategoryService
{
    public Task<IReadOnlyList<CategoryDto>> ListAsync(bool activeOnly, CancellationToken ct) => categories.ListAsync(activeOnly, ct);

    public async Task<CategoryDto> CreateAsync(CategoryInput input, CancellationToken ct)
    {
        var name = input.Name?.Trim() ?? "";
        if (name.Length == 0 || await categories.NameExistsAsync(name, null, ct)) throw new AppException("Category name must be unique and non-empty.", 400);
        var category = new ServiceCategory { Name = name, Description = input.Description?.Trim() ?? "", IsActive = input.IsActive };
        await categories.AddAsync(category, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return new CategoryDto(category.Id, category.Name, category.Description, category.IsActive);
    }

    public async Task UpdateAsync(Guid id, CategoryInput input, CancellationToken ct)
    {
        var category = await categories.FindAsync(id, ct) ?? throw new AppException("Category not found.", 404);
        var name = input.Name?.Trim() ?? "";
        if (name.Length == 0 || await categories.NameExistsAsync(name, id, ct)) throw new AppException("Category name must be unique and non-empty.", 400);
        category.Name = name; category.Description = input.Description?.Trim() ?? ""; category.IsActive = input.IsActive;
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var category = await categories.FindAsync(id, ct) ?? throw new AppException("Category not found.", 404);
        if (await categories.HasRequestsAsync(id, ct)) throw new AppException("A category referenced by a request cannot be deleted; deactivate it instead.", 409);
        categories.Remove(category);
        await unitOfWork.SaveChangesAsync(ct);
    }
}

public sealed class TechnicianService(ITechnicianRepository technicians, ICategoryRepository categories, IRefreshTokenRepository refreshTokens, UserManager<ApplicationUser> users, IUnitOfWork unitOfWork) : ITechnicianService
{
    public Task<IReadOnlyList<TechnicianDto>> SearchAsync(string? search, Guid? categoryId, bool? available, CancellationToken ct) => technicians.SearchAsync(search, categoryId, available, ct);

    public async Task<TechnicianDto> CreateAsync(TechnicianCreateRequest input, CancellationToken ct)
    {
        var email = input.Email?.Trim().ToLowerInvariant() ?? "";
        if (string.IsNullOrWhiteSpace(input.DisplayName)) throw new AppException("Display name is required.");
        if (!email.Contains('@')) throw new AppException("A valid email address is required.");
        if (await users.FindByEmailAsync(email) is not null) throw new AppException("A user with that email already exists.", 409);
        var validCategories = await categories.ExistingIdsAsync(input.CategoryIds ?? [], ct);
        var user = new ApplicationUser { Email = email, UserName = email, DisplayName = input.DisplayName.Trim(), PhoneNumber = input.PhoneNumber?.Trim(), Role = UserRole.Technician };
        var id = await unitOfWork.ExecuteInTransactionAsync(async () =>
        {
            var created = await users.CreateAsync(user, input.Password ?? "");
            if (!created.Succeeded) throw new AppException(string.Join(" ", created.Errors.Select(e => e.Description)), 400);
            await users.AddToRoleAsync(user, nameof(UserRole.Technician));
            var profile = new TechnicianProfile { UserId = user.Id, IsAvailable = input.IsAvailable };
            foreach (var categoryId in validCategories) profile.TechnicianCategories.Add(new TechnicianCategory { TechnicianId = user.Id, CategoryId = categoryId });
            await technicians.AddAsync(profile, ct);
            await unitOfWork.SaveChangesAsync(ct);
            return user.Id;
        }, ct);
        return (await technicians.GetDtoAsync(id, ct))!;
    }

    public async Task UpdateAsync(Guid id, TechnicianUpdateRequest input, CancellationToken ct)
    {
        var profile = await technicians.FindAsync(id, ct) ?? throw new AppException("Technician not found.", 404);
        if (string.IsNullOrWhiteSpace(input.DisplayName)) throw new AppException("Display name is required.");
        profile.User.DisplayName = input.DisplayName.Trim();
        profile.User.PhoneNumber = input.PhoneNumber?.Trim();
        profile.IsAvailable = input.IsAvailable;
        // Many-to-many sync: remove skills that were unticked, add the new ones (the composite key keeps each pair unique).
        var wanted = (await categories.ExistingIdsAsync(input.CategoryIds ?? [], ct)).ToHashSet();
        foreach (var skill in profile.TechnicianCategories.Where(x => !wanted.Contains(x.CategoryId)).ToList()) profile.TechnicianCategories.Remove(skill);
        foreach (var categoryId in wanted.Where(c => profile.TechnicianCategories.All(x => x.CategoryId != c))) profile.TechnicianCategories.Add(new TechnicianCategory { TechnicianId = id, CategoryId = categoryId });
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var profile = await technicians.FindAsync(id, ct) ?? throw new AppException("Technician not found.", 404);
        if (await technicians.HasRequestsAsync(id, ct)) throw new AppException("This technician has assigned or past requests and cannot be deleted. Mark them unavailable instead.", 409);
        await unitOfWork.ExecuteInTransactionAsync(async () =>
        {
            await refreshTokens.RemoveForUserAsync(id, ct);
            profile.TechnicianCategories.Clear();
            technicians.Remove(profile);
            await unitOfWork.SaveChangesAsync(ct);
            var deleted = await users.DeleteAsync(profile.User);
            if (!deleted.Succeeded) throw new AppException("The technician could not be deleted.", 400);
            return true;
        }, ct);
    }
}
