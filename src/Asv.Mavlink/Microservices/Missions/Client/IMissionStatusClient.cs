using Asv.Mavlink.Common;
using R3;

namespace Asv.Mavlink;

/// <summary>
/// Provides raw mission execution status streams (<c>MISSION_CURRENT</c> and <c>MISSION_ITEM_REACHED</c>).
/// </summary>
public interface IMissionStatusClient
{
    /// <summary>
    /// Gets the raw <see cref="MissionCurrentPayload"/> received from the latest MISSION_CURRENT packet,
    /// or <c>null</c> before any packet has arrived.
    /// </summary>
    /// <value>The latest MISSION_CURRENT payload, or <c>null</c> if none has been received yet.</value>
    ReadOnlyReactiveProperty<MissionCurrentPayload?> RawMissionCurrent { get; }

    /// <summary>
    /// Gets an observable stream that emits the sequence number every time a MISSION_ITEM_REACHED packet arrives.
    /// Repeated packets with the same sequence number are not deduplicated.
    /// </summary>
    Observable<ushort> OnMissionReached { get; }
}
