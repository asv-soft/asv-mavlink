using JetBrains.Annotations;
using Xunit;

namespace Asv.Mavlink.Test;

[TestSubject(typeof(Px4CopterMissionProgressClient))]
public sealed class Px4CopterMissionProgressClientTest(ITestOutputHelper log)
    : MissionProgressClientTestBase(log)
{
    public static TheoryData<ICustomMode, bool> Modes =>
        new()
        {
            { Px4Mode.TakeOff, false },
            { Px4Mode.Land, false },
            { Px4Mode.RTL, false },
            { Px4Mode.Mission, true },
        };

    protected override ICustomMode MissionMode => Px4Mode.Mission;
    protected override ICustomMode NonMissionMode => Px4Mode.Loiter;
    protected override ushort MatchingTotalForTwoItems => 2;
    protected override ushort OtherAutopilotTotalForTwoItems => 1;

    protected override MissionProgressClient CreateProgressClient(
        IMissionClientEx missionClient,
        IMissionStatusClient missionStatusClient,
        IPositionClientEx positionClient,
        IGnssClientEx gnssClient,
        IModeClient modeClient
    ) =>
        new Px4CopterMissionProgressClient(
            missionClient,
            missionStatusClient,
            positionClient,
            gnssClient,
            modeClient
        );

    [Theory]
    [MemberData(nameof(Modes))]
    public void State_Px4AutoSubMode_MatchesExpectedAvailability(
        ICustomMode mode,
        bool expectedHasValue
    )
    {
        // Arrange
        var sut = Client;
        AddWaypoint(0, Wp1);
        AddWaypoint(1, Wp2);
        IsSynced.Value = true;
        IsArmed.Value = true;
        SetMissionCurrent(1);
        Position.Value = Midpoint(Wp1, Wp2);

        // Act
        Mode.Value = mode;

        // Assert
        Assert.Equal(expectedHasValue, sut.State.CurrentValue.HasValue);
    }
}
