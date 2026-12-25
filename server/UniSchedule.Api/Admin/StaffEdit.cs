using System.Security.Cryptography;
using System.Text.Json;

namespace UniSchedule.Api.Admin;

internal static class StaffEdit
{
    // Compare exactly the resource the form replaces, under the same write lock as the save.
    internal static string EditRevision(object state) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(state)));
    internal static IResult Changed(string subject) => Results.Json(new
    {
        code = "stale_edit",
        error = $"{subject} changed since you opened it. Review the latest version before saving.",
    }, statusCode: StatusCodes.Status409Conflict);
}
