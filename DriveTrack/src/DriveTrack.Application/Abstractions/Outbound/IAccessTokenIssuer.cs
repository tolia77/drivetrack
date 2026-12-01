using DriveTrack.Application.Abstractions.Persistence;

namespace DriveTrack.Application.Abstractions.Outbound;

public interface IAccessTokenIssuer
{
    string Issue(UserAccount account);
}
