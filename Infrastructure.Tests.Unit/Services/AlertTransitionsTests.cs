namespace Infrastructure.Tests.Unit.Services;

using Infrastructure.Models;
using Infrastructure.Services;
using Infrastructure.Tests.Unit.TestSupport;

[Trait("Category", "Unit")]
public sealed class AlertTransitionsTests
{
    [Fact]
    public void Decide_UnhealthyBelowTheThreshold_SendsNothing()
    {
        // Arrange
        var failuresSoFar = Generated.NewConsecutiveFailureCount();
        var threshold = failuresSoFar + Generated.NewConsecutiveFailureCount();
        var previous = new AlertTracking(failuresSoFar, Alerted: false);

        // Act
        var decision = AlertTransitions.Decide(previous, ServiceStatus.Unhealthy, threshold, inMaintenance: false);

        // Assert
        Assert.Equal(new AlertDecision(new AlertTracking(failuresSoFar + 1, Alerted: false), AlertAction.None), decision);
    }

    [Fact]
    public void Decide_UnhealthyReachingTheThreshold_SendsOneAlert()
    {
        // Arrange
        var threshold = Generated.NewConsecutiveFailureCount();
        var previous = new AlertTracking(threshold - 1, Alerted: false);

        // Act
        var decision = AlertTransitions.Decide(previous, ServiceStatus.Unhealthy, threshold, inMaintenance: false);

        // Assert
        Assert.Equal(new AlertDecision(new AlertTracking(threshold, Alerted: true), AlertAction.SendAlert), decision);
    }

    [Fact]
    public void Decide_UnhealthyAfterTheAlert_SendsNothingMore()
    {
        // Arrange
        var threshold = Generated.NewConsecutiveFailureCount();
        var previous = new AlertTracking(threshold, Alerted: true);

        // Act
        var decision = AlertTransitions.Decide(previous, ServiceStatus.Unhealthy, threshold, inMaintenance: false);

        // Assert
        Assert.Equal(new AlertDecision(new AlertTracking(threshold + 1, Alerted: true), AlertAction.None), decision);
    }

    [Fact]
    public void Decide_HealthyAfterAnAlert_SendsOneRecovery()
    {
        // Arrange
        var threshold = Generated.NewConsecutiveFailureCount();
        var previous = new AlertTracking(threshold, Alerted: true);

        // Act
        var decision = AlertTransitions.Decide(previous, ServiceStatus.Healthy, threshold, inMaintenance: false);

        // Assert
        Assert.Equal(new AlertDecision(new AlertTracking(HealthFixtureConstants.NoFailures,Alerted: false), AlertAction.SendRecovery), decision);
    }

    [Fact]
    public void Decide_HealthyAfterABlipThatNeverAlerted_SendsNoRecovery()
    {
        // Arrange
        var threshold = Generated.NewConsecutiveFailureCount();
        var previous = new AlertTracking(threshold - 1, Alerted: false);

        // Act
        var decision = AlertTransitions.Decide(previous, ServiceStatus.Healthy, threshold, inMaintenance: false);

        // Assert
        Assert.Equal(new AlertDecision(new AlertTracking(HealthFixtureConstants.NoFailures,Alerted: false), AlertAction.None), decision);
    }

    [Fact]
    public void Decide_DegradedResetsTheCountAndKeepsAnEarlierAlert()
    {
        // Arrange
        var threshold = Generated.NewConsecutiveFailureCount();
        var previous = new AlertTracking(threshold, Alerted: true);

        // Act
        var decision = AlertTransitions.Decide(previous, ServiceStatus.Degraded, threshold, inMaintenance: false);

        // Assert
        Assert.Equal(new AlertDecision(new AlertTracking(HealthFixtureConstants.NoFailures,Alerted: true), AlertAction.None), decision);
    }

    [Fact]
    public void Decide_FirstPollUnhealthyAtTheMinimumThreshold_AlertsAtOnce()
    {
        // Arrange
        var previous = default(AlertTracking);

        // Act
        var decision = AlertTransitions.Decide(previous, ServiceStatus.Unhealthy, HealthFixtureConstants.FirstFailure, inMaintenance: false);

        // Assert
        Assert.Equal(AlertAction.SendAlert, decision.Action);
    }

    [Fact]
    public void Decide_UnhealthyReachingTheThresholdInAMaintenanceWindow_SendsNothingAndStaysUnalerted()
    {
        // Arrange
        var threshold = Generated.NewConsecutiveFailureCount();
        var previous = new AlertTracking(threshold - 1, Alerted: false);

        // Act
        var decision = AlertTransitions.Decide(previous, ServiceStatus.Unhealthy, threshold, inMaintenance: true);

        // Assert
        Assert.Equal(new AlertDecision(new AlertTracking(threshold, Alerted: false), AlertAction.None), decision);
    }

    [Fact]
    public void Decide_StillUnhealthyOnTheFirstPollAfterAMaintenanceWindow_SendsOneAlert()
    {
        // Arrange
        var threshold = Generated.NewConsecutiveFailureCount();
        var previous = new AlertTracking(threshold, Alerted: false);

        // Act
        var decision = AlertTransitions.Decide(previous, ServiceStatus.Unhealthy, threshold, inMaintenance: false);

        // Assert
        Assert.Equal(new AlertDecision(new AlertTracking(threshold + 1, Alerted: true), AlertAction.SendAlert), decision);
    }
}
