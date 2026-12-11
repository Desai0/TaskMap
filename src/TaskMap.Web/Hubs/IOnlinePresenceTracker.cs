namespace TaskMap.Web.Hubs;

public interface IOnlinePresenceTracker
{
    void AddConnection(string connectionId, string userId, string fullName);
    (string UserId, string FullName, IReadOnlyCollection<int> LeftProjectIds)? RemoveConnection(string connectionId);
    IReadOnlyList<OnlineUserDto> JoinProject(string connectionId, int projectId);
    IReadOnlyList<OnlineUserDto> LeaveProject(string connectionId, int projectId);
    IReadOnlyList<OnlineUserDto> GetOnlineUsersForProject(int projectId);
}
