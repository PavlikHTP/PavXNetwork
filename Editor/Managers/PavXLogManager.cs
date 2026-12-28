#if UNITY_EDITOR
using System;
using System.Collections.Generic;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
public static class PavXLogManager
{
    private const int MaxLogs = 100;
    private static readonly List<PavXLogData> _logs = new List<PavXLogData>();
    public static IReadOnlyList<PavXLogData> Logs => _logs;
    
    public static event Action OnLogAdded;

    public static void Log(string message, NetLogType type = NetLogType.Info)
    {
        _logs.Add(new PavXLogData {
            msg = message,
            type = type,
            time = DateTime.Now.ToString("HH:mm:ss")
        });

        if (_logs.Count > MaxLogs) _logs.RemoveAt(0);
        OnLogAdded?.Invoke();
    }

    public static string GetLogColor(NetLogType type)
    {
        return type switch {
            NetLogType.Success => "#4CAF50",
            NetLogType.Warning => "#FFC107",
            NetLogType.Error => "#F44336",
            _ => "#D1D1D1"
        };
        
    }
    public static void Clear()
    {
        _logs.Clear();
        OnLogAdded?.Invoke();
    }
}
#endif
