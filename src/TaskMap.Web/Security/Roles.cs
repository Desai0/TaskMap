namespace TaskMap.Web.Security;

public static class Roles
{
    public const string Admin = "Admin";
    public const string Maintainer = "Maintainer";
    public const string User = "User";

    public static readonly IReadOnlyList<string> All = [Admin, Maintainer, User];
}
