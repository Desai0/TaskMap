using TaskMap.Web.Data.Entities;

namespace TaskMap.Web.Security;

public interface IJwtTokenService
{
    (string Token, DateTime ExpiresAtUtc) CreateToken(AppUser user, IList<string> roles);
}
