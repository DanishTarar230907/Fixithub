using FixItHub.Domain;

namespace FixItHub.Tests;

public sealed class RequestRulesTests
{
    [Fact]
    public void AllowsOnlyRequiredForwardTransitions()
    {
        Assert.True(RequestRules.CanTransition(RequestStatus.Submitted, RequestStatus.Assigned));
        Assert.True(RequestRules.CanTransition(RequestStatus.Assigned, RequestStatus.InProgress));
        Assert.True(RequestRules.CanTransition(RequestStatus.InProgress, RequestStatus.Completed));
        Assert.True(RequestRules.CanTransition(RequestStatus.Submitted, RequestStatus.Cancelled));
        Assert.False(RequestRules.CanTransition(RequestStatus.Completed, RequestStatus.InProgress));
        Assert.False(RequestRules.CanTransition(RequestStatus.Cancelled, RequestStatus.Assigned));
    }
}
