using JetBrains.Annotations;
using Xunit;

namespace Asv.Mavlink.Test;

[TestSubject(typeof(ArduCopterMissionProgressClient))]
public sealed class ArduCopterMissionProgressClientTest(ITestOutputHelper log)
    : MissionProgressClientTestBase(log)
{
    public static TheoryData<ICustomMode, bool> Modes =>
        new()
        {
            { ArduCopterMode.Guided, false },
            { ArduCopterMode.Loiter, false },
            { ArduCopterMode.Rtl, false },
            { ArduCopterMode.Auto, true },
        };

    protected override ICustomMode MissionMode => ArduCopterMode.Auto;
    protected override ICustomMode NonMissionMode => ArduCopterMode.Stabilize;
    protected override ushort MatchingTotalForTwoItems => 1;
    protected override ushort OtherAutopilotTotalForTwoItems => 2;

    protected override MissionProgressClient CreateProgressClient(
        IMissionClientEx missionClient,
        IMissionStatusClient missionStatusClient,
        IPositionClientEx positionClient,
        IGnssClientEx gnssClient,
        IModeClient modeClient
    ) =>
        new ArduCopterMissionProgressClient(
            missionClient,
            missionStatusClient,
            positionClient,
            gnssClient,
            modeClient
        );

    [Theory]
    [MemberData(nameof(Modes))]
    public void State_ArduCopterMode_MatchesExpectedAvailability(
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
