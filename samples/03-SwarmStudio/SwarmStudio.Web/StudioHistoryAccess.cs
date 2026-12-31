using System.Net;
using Microsoft.AspNetCore.Http;

namespace SwarmStudio.Web;

public sealed class StudioHistoryAccess
{
    public StudioHistoryAccess(IHttpContextAccessor? accessor = null)
    {
        var address = accessor?.HttpContext?.Connection.RemoteIpAddress;
        IsAuthorized = address is null
            ? accessor is null
            : IPAddress.IsLoopback(address);
    }

    public bool IsAuthorized { get; }

    public void EnsureAuthorized()
    {
        if (!IsAuthorized)
        {
            throw new UnauthorizedAccessException("Execution History is available only to local Studio clients.");
        }
    }
}
