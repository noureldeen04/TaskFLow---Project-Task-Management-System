using System.Collections.Concurrent;

namespace TaskFlow_Project_Managment_System.Services;

public sealed class BoardPresenceTracker
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, string>> _boards = new();

    public IReadOnlyCollection<string> Join(string boardId, string connectionId, string name)
    {
        var board = _boards.GetOrAdd(boardId, _ => new ConcurrentDictionary<string, string>());
        board[connectionId] = name;
        return Snapshot(board);
    }

    public IReadOnlyCollection<string> Leave(string boardId, string connectionId)
    {
        if (!_boards.TryGetValue(boardId, out var board)) return Array.Empty<string>();
        board.TryRemove(connectionId, out _);
        if (board.IsEmpty) _boards.TryRemove(boardId, out _);
        return Snapshot(board);
    }

    public IReadOnlyCollection<(string BoardId, IReadOnlyCollection<string> Users)> LeaveAll(string connectionId)
    {
        var updates = new List<(string BoardId, IReadOnlyCollection<string> Users)>();
        foreach (var entry in _boards)
        {
            if (entry.Value.TryRemove(connectionId, out _))
            {
                if (entry.Value.IsEmpty) _boards.TryRemove(entry.Key, out _);
                updates.Add((entry.Key, Snapshot(entry.Value)));
            }
        }
        return updates;
    }

    private static IReadOnlyCollection<string> Snapshot(ConcurrentDictionary<string, string> board) =>
        board.Values.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
}