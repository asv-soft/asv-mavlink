using System.Threading;
using System.Threading.Tasks;

namespace Asv.Mavlink
{
    /// <summary>
    /// Represents a client for sending RTCM differential correction data via MAVLink <c>GPS_RTCM_DATA</c> messages.
    /// </summary>
    public interface IDgpsClient : IMavlinkMicroserviceClient
    {
        /// <summary>
        /// Sends an RTCM correction message as one or more MAVLink <c>GPS_RTCM_DATA</c> packets.
        /// </summary>
        /// <remarks>
        /// Messages up to 720 bytes are split into up to 4 packets of at most 180 bytes each.
        /// Messages longer than 720 bytes are logged as an error and skipped without throwing an exception.
        /// <c>GPS_RTCM_DATA</c> carries no target system or component fields and is sent without delivery acknowledgement.
        /// </remarks>
        /// <param name="data">Buffer containing the RTCM message bytes to send.</param>
        /// <param name="length">Number of bytes from <paramref name="data"/> to send, starting at index 0 (up to 720 bytes).</param>
        /// <param name="cancel">Cancellation token for the send operation.</param>
        /// <returns>
        /// A task that completes once all packets for the message have been sent, or immediately if <paramref name="length"/> exceeds 720 bytes.
        /// </returns>
        Task SendRtcmData(byte[] data, int length, CancellationToken cancel);
    }
}