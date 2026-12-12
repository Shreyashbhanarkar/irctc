using Microsoft.Extensions.Options;
using RailBook.BuildingBlocks.Auth;
using RailBook.BuildingBlocks.Errors;
using RailBook.BuildingBlocks.WaitingRoom;
using Yarp.ReverseProxy.Model;

namespace RailBook.Gateway;

/// <summary>
/// Proxy-pipeline step for routes with metadata <c>Admission: required</c>.
/// While a waiting-room window is open, the caller must present a pass issued
/// to them for that window; outside windows requests flow straight through.
/// </summary>
internal static class Admission
{
    public const string MetadataKey = "Admission";

    public static async Task CheckAsync(HttpContext http, Func<Task> next)
    {
        var route = http.GetReverseProxyFeature().Route.Config;
        if (route.Metadata?.TryGetValue(MetadataKey, out var mode) == true && mode == "required")
        {
            var options = http.RequestServices.GetRequiredService<IOptionsMonitor<WaitingRoomOptions>>().CurrentValue;
            var now = http.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();
            var window = WaitingRoomSchedule.Active(options, now);
            if (window is not null)
            {
                var pass = http.Request.Headers[AdmissionPass.Header].ToString();
                if (!AdmissionPass.IsValid(options.PassSecret, pass, http.User.UserId(), window.Id, now))
                {
                    throw new AppException(StatusCodes.Status403Forbidden, "admission_required", "Waiting room",
                        "Bookings are going through the waiting room right now. Join the queue to continue.");
                }
            }
        }

        await next();
    }
}
