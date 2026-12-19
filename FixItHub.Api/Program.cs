using System.Text;
using FixItHub.Api;
using FixItHub.Application;
using FixItHub.Domain;
using FixItHub.Infrastructure;
using FixItHub.Infrastructure.Assistant;
using FixItHub.Infrastructure.Caching;
using FixItHub.Infrastructure.Repositories;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;
var key = config["Jwt:Key"];
if (string.IsNullOrWhiteSpace(key) || key.Length < 32) throw new InvalidOperationException("Jwt:Key must be supplied through user secrets or deployment configuration (Jwt__Key) and must contain at least 32 characters.");
var connection = config.GetConnectionString("Default") ?? throw new InvalidOperationException("ConnectionStrings:Default (PostgreSQL) is not configured. Set ConnectionStrings__Default.");

builder.Services.AddDbContext<FixItHubDbContext>(options => options.UseNpgsql(connection, npgsql => npgsql.EnableRetryOnFailure(3)));
builder.Services.AddScoped<IUnitOfWork>(s => s.GetRequiredService<FixItHubDbContext>());
builder.Services.AddIdentityCore<ApplicationUser>(options =>
{
    options.User.RequireUniqueEmail = true;
    options.Password.RequiredLength = 8;
    options.Password.RequireDigit = true;
    options.Password.RequireLowercase = false;
    options.Password.RequireUppercase = false;
    options.Password.RequireNonAlphanumeric = false;
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
}).AddRoles<Microsoft.AspNetCore.Identity.IdentityRole<Guid>>().AddEntityFrameworkStores<FixItHubDbContext>();

// ---- Caching: IMemoryCache (category catalogue) + Redis (coordinator summary) ----
builder.Services.Configure<CacheOptions>(config.GetSection(CacheOptions.Section));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddMemoryCache();
var redis = config.GetConnectionString("Redis");
if (!string.IsNullOrWhiteSpace(redis))
    // AbortOnConnectFail=false + short timeouts: Redis being down degrades to database reads instead of failing requests.
    builder.Services.AddStackExchangeRedisCache(o => { o.Configuration = redis; o.InstanceName = "fixithub:"; o.ConfigurationOptions = StackExchange.Redis.ConfigurationOptions.Parse(redis); o.ConfigurationOptions.AbortOnConnectFail = false; o.ConfigurationOptions.ConnectTimeout = 1500; o.ConfigurationOptions.SyncTimeout = 1500; o.ConfigurationOptions.AsyncTimeout = 1500; o.ConfigurationOptions.ConnectRetry = 1; });
else
    builder.Services.AddDistributedMemoryCache(); // local development without Redis only
builder.Services.AddSingleton<ICacheMetrics, CacheMetrics>();
builder.Services.AddSingleton<IServerCacheInvalidator, ServerCacheInvalidator>();

// ---- Repositories and use cases (Clean Architecture: abstractions in Application, adapters in Infrastructure) ----
builder.Services.AddScoped<IRequestRepository, RequestRepository>();
builder.Services.AddScoped<ICategoryRepository, CategoryRepository>();
builder.Services.AddScoped<ITechnicianRepository, TechnicianRepository>();
builder.Services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
builder.Services.AddScoped<IProcessedOperationRepository, ProcessedOperationRepository>();
builder.Services.AddScoped<IAssistantRepository, AssistantRepository>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<RequestService>();
builder.Services.AddScoped<IRequestReader>(s => s.GetRequiredService<RequestService>());
builder.Services.AddScoped<IRequestWorkflow>(s => new InvalidatingRequestWorkflow(s.GetRequiredService<RequestService>(), s.GetRequiredService<IServerCacheInvalidator>()));
builder.Services.AddScoped<CategoryService>();
builder.Services.AddScoped<ICategoryService>(s => ActivatorUtilities.CreateInstance<CachedCategoryService>(s, s.GetRequiredService<CategoryService>()));
builder.Services.AddScoped<ITechnicianService, TechnicianService>();
builder.Services.AddScoped<ReportService>();
builder.Services.AddScoped<IReportReader>(s => ActivatorUtilities.CreateInstance<CachedReportReader>(s, (IReportReader)s.GetRequiredService<ReportService>()));
builder.Services.AddScoped<SyncService>();
builder.Services.AddScoped<ISyncService>(s => new InvalidatingSyncService(s.GetRequiredService<SyncService>(), s.GetRequiredService<IServerCacheInvalidator>()));

// ---- Assistant (RAG). Provider credentials/model are server configuration only. ----
builder.Services.Configure<AssistantOptions>(config.GetSection("Assistant"));
builder.Services.Configure<OpenAiOptions>(config.GetSection(OpenAiOptions.Section));
builder.Services.AddScoped<IAssistantContextProvider, AssistantContextProvider>();
builder.Services.AddScoped<IChatCompletionProvider, OpenAiChatProvider>();
builder.Services.AddScoped<IAssistantService, AssistantService>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options => options.TokenValidationParameters = new TokenValidationParameters { ValidateIssuerSigningKey = true, IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), ValidateIssuer = false, ValidateAudience = false, ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30) });
builder.Services.AddAuthorization(); builder.Services.AddControllers(); builder.Services.AddOpenApi();
builder.Services.AddHealthChecks().AddDbContextCheck<FixItHubDbContext>("postgres", tags: ["ready"]).AddCheck<RedisHealthCheck>("redis", failureStatus: HealthStatus.Degraded, tags: ["ready"]);
builder.Services.Configure<ForwardedHeadersOptions>(o => { o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto; o.KnownIPNetworks.Clear(); o.KnownProxies.Clear(); });

var app = builder.Build();

// Reproducible initialisation: apply EF Core migrations and seed data. Disable in production with Database__MigrateOnStartup=false and run "--migrate-only" as a job.
var migrateOnly = args.Contains("--migrate-only");
if (migrateOnly || config.GetValue("Database:MigrateOnStartup", true))
{
    using var scope = app.Services.CreateScope();
    var database = scope.ServiceProvider.GetRequiredService<FixItHubDbContext>();
    await database.Database.MigrateAsync();
    if (config.GetValue("Database:Seed", true)) await SeedData.InitializeAsync(database);
    if (migrateOnly) { app.Logger.LogInformation("Migrations applied and seed data ensured; exiting (--migrate-only)."); return; }
}
app.UseForwardedHeaders();
if (app.Environment.IsDevelopment()) app.MapOpenApi();
if (config.GetValue("Https:Redirect", true)) app.UseHttpsRedirection();
app.UseAuthentication(); app.UseAuthorization();
app.Use(async (context, next) => { try { await next(); } catch (AppException ex) { context.Response.StatusCode = ex.StatusCode; await context.Response.WriteAsJsonAsync(new { error = ex.Message }); } });
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = c => c.Tags.Contains("ready") });
app.MapControllers(); app.Run();

public partial class Program;
