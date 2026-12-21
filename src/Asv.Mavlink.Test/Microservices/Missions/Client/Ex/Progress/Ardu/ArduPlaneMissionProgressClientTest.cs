using JetBrains.Annotations;
using Xunit;

namespace Asv.Mavlink.Test;

[TestSubject(typeof(ArduPlaneMissionProgressClient))]
public sealed class ArduPlaneMissionProgressClientTest(ITestOutputHelper log)
    : MissionProgressClientTestBase(log)
{
    public static TheoryData<ICustomMode, bool> Modes =>
        new()
        {
            { ArduPlaneMode.Guided, false },
            { ArduPlaneMode.Qloiter, false },
            { ArduPlaneMode.Rtl, false },
            { ArduPlaneMode.Auto, true },
        };

    protected override ICustomMode MissionMode => ArduPlaneMode.Auto;
    protected override ICustomMode NonMissionMode => ArduPlaneMode.Manual;
    protected override ushort OtherAutopilotTotalForTwoExecutableWaypoints => 3;
    protected override int NonExecutableLeadingItems => 1;

    [Theory]
    [MemberData(nameof(Modes))]
    public void State_ArduPlaneMode_MatchesExpectedAvailability(
        ICustomMode mode,
        bool expectedHasValue
    )
    {
        // Arrange
        var sut = Client;
        AddLeadingNonExecutableItemIfNeeded();
        AddWaypoint(FirstExecutableSeq, Wp1);
        AddWaypoint(SecondExecutableSeq, Wp2);
        IsSynced.Value = true;
        IsArmed.Value = true;
        SetMissionCurrent(SecondExecutableSeq);
        Position.Value = Midpoint(Wp1, Wp2);

        // Act
        Mode.Value = mode;

        // Assert
        Assert.Equal(expectedHasValue, sut.State.CurrentValue is not null);
        Assert.Equal(expectedHasValue, sut.ItemState.CurrentValue is not null);
    }

    protected override MissionProgressClient CreateProgressClient(
        IMissionClientEx missionClient,
        IMissionStatusClient missionStatusClient,
        IPositionClientEx positionClient,
        IGnssClientEx gnssClient,
        IModeClient modeClient,
        IMissionRouteProgressCalculator routeCalculator
    ) =>
        new ArduPlaneMissionProgressClient(
            missionClient,
            missionStatusClient,
            positionClient,
            gnssClient,
            modeClient,
            routeCalculator
        );
}
