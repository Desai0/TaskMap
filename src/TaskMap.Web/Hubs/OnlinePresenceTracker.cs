using System.Collections.Concurrent;

namespace TaskMap.Web.Hubs;

public sealed class OnlinePresenceTracker : IOnlinePresenceTracker
{
    private readonly ConcurrentDictionary<string, ConnectionEntry> _connections = new(StringComparer.Ordinal);

    public void AddConnection(string connectionId, string userId, string fullName)
    {
        _connections[connectionId] = new ConnectionEntry(userId, fullName);
    }

    public (string UserId, string FullName, IReadOnlyCollection<int> LeftProjectIds)? RemoveConnection(string connectionId)
    {
        if (!_connections.TryRemove(connectionId, out var entry))
        {
            return null;
        }

        return (entry.UserId, entry.FullName, entry.SnapshotProjects());
    }

    public IReadOnlyList<OnlineUserDto> JoinProject(string connectionId, int projectId)
    {
        if (_connections.TryGetValue(connectionId, out var entry))
        {
            entry.AddProject(projectId);
        }

        return GetOnlineUsersForProject(projectId);
    }

    public IReadOnlyList<OnlineUserDto> LeaveProject(string connectionId, int projectId)
    {
        if (_connections.TryGetValue(connectionId, out var entry))
        {
            entry.RemoveProject(projectId);
        }

        return GetOnlineUsersForProject(projectId);
    }

    public IReadOnlyList<OnlineUserDto> GetOnlineUsersForProject(int projectId)
    {
        var users = new Dictionary<string, OnlineUserDto>(StringComparer.Ordinal);

        foreach (var entry in _connections.Values)
        {
            if (entry.IsInProject(projectId))
            {
                users.TryAdd(entry.UserId, new OnlineUserDto(entry.UserId, entry.FullName));
            }
        }

        return users.Values
            .OrderBy(u => u.FullName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private sealed class ConnectionEntry(string userId, string fullName)
    {
        private readonly Lock _lock = new();
        private readonly HashSet<int> _projectIds = [];

        public string UserId { get; } = userId;
        public string FullName { get; } = fullName;

        public void AddProject(int projectId)
        {
            lock (_lock)
            {
                _projectIds.Add(projectId);
            }
        }

        public void RemoveProject(int projectId)
        {
            lock (_lock)
            {
                _projectIds.Remove(projectId);
            }
        }

        public bool IsInProject(int projectId)
        {
            lock (_lock)
            {
                return _projectIds.Contains(projectId);
            }
        }

        public IReadOnlyCollection<int> SnapshotProjects()
        {
            lock (_lock)
            {
                return _projectIds.ToArray();
            }
        }
    }
}
