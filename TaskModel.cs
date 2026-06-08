using System;

namespace PsScheduleHelper
{
    public class TaskModel
    {
        public string TaskName { get; set; } = string.Empty;
        public string ScriptPath { get; set; } = string.Empty;
        public DateTime? LastRunTime { get; set; }
        public string LastTaskResult { get; set; } = string.Empty;
        public DateTime? NextRunTime { get; set; }
        public string LogPath { get; set; } = string.Empty;
        public string TriggerText { get; set; } = string.Empty;
        public bool IsHighestPrivilege { get; set; }
        public string IsHighestPrivilegeText => IsHighestPrivilege ? "はい" : "いいえ";
    }
}
