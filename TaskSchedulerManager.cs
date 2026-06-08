using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.RegularExpressions;
using Microsoft.Win32.TaskScheduler;

namespace PsScheduleHelper
{
    public partial class TaskSchedulerManager
    {
        private const string TaskFolderName = "PsScheduleHelper";

        [GeneratedRegex(@"&\s*'([^']+)'\s*\*>\s*'([^']+)'", RegexOptions.IgnoreCase)]
        private static partial Regex CommandArgumentsRegex();

        [GeneratedRegex(@"-File\s+""([^""]+)""", RegexOptions.IgnoreCase)]
        private static partial Regex FileArgumentRegex();
        
        private static TaskFolder GetOrCreateFolder(TaskService ts)
        {
            return ts.RootFolder.SubFolders.FirstOrDefault(f => f.Name.Equals(TaskFolderName, StringComparison.OrdinalIgnoreCase)) 
                   ?? ts.RootFolder.CreateFolder(TaskFolderName);
        }

        public static string GetDefaultLogDirectory()
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "PsScheduleHelper", "Logs");
            if (!Directory.Exists(path))
            {
                try
                {
                    Directory.CreateDirectory(path);
                    
                    // WindowsのACLでEveryoneに書き込み・変更権限を付与 (一般ユーザー権限タスクでのログ出力を可能にするため)
                    try
                    {
                        var di = new DirectoryInfo(path);
                        var dSecurity = di.GetAccessControl();
                        var everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
                        
                        var rule = new FileSystemAccessRule(
                            everyone,
                            FileSystemRights.Modify | FileSystemRights.Synchronize,
                            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                            PropagationFlags.None,
                            AccessControlType.Allow);
                        
                        dSecurity.AddAccessRule(rule);
                        di.SetAccessControl(dSecurity);
                    }
                    catch
                    {
                        // ACL設定失敗時はサイレントに無視 (環境依存のセキュリティ制限等を考慮)
                    }
                }
                catch
                {
                    // フォールバックとしてTEMPを使用
                    try
                    {
                        path = Path.Combine(Path.GetTempPath(), "PsScheduleHelper", "Logs");
                        Directory.CreateDirectory(path);
                    }
                    catch
                    {
                        // 最悪のケースとしてTEMPディレクトリ自体を返す
                        path = Path.GetTempPath();
                    }
                }
            }
            return path;
        }

        public List<TaskModel> GetTasks()
        {
            var taskList = new List<TaskModel>();
            using (var ts = new TaskService())
            {
                var folder = ts.RootFolder.SubFolders.FirstOrDefault(f => f.Name.Equals(TaskFolderName, StringComparison.OrdinalIgnoreCase));
                if (folder == null) return taskList;

                try
                {
                    foreach (var task in folder.Tasks)
                    {
                        try
                        {
                            var model = new TaskModel
                            {
                                TaskName = task.Name,
                                // Windows Task Scheduler の未実行時の sentinel 値 (DateTime.MinValue) を null に変換
                                LastRunTime = task.LastRunTime == DateTime.MinValue ? null : task.LastRunTime,
                                LastTaskResult = GetResultString(task.LastTaskResult),
                                NextRunTime = task.NextRunTime == DateTime.MinValue ? null : task.NextRunTime,
                                TriggerText = string.Join(", ", task.Definition.Triggers.Select(t => t.ToString())),
                                IsHighestPrivilege = task.Definition.Principal.RunLevel == TaskRunLevel.Highest
                            };

                            // アクションからスクリプトパスとログパスをパース
                            if (task.Definition.Actions.FirstOrDefault() is ExecAction execAction)
                            {
                                ParseArguments(execAction.Arguments, out string scriptPath, out string logPath);
                                model.ScriptPath = scriptPath;
                                model.LogPath = logPath;
                            }

                            taskList.Add(model);
                        }
                        finally
                        {
                            task.Dispose();
                        }
                    }
                }
                finally
                {
                    folder.Dispose();
                }
            }
            return taskList;
        }

        private string GetResultString(int code)
        {
            return code == 0 ? "成功 (0)" : $"エラー (0x{(uint)code:X8})";
        }

        private void ParseArguments(string arguments, out string scriptPath, out string logPath)
        {
            scriptPath = "";
            logPath = "";

            if (string.IsNullOrEmpty(arguments)) return;

            var match = CommandArgumentsRegex().Match(arguments);
            if (match.Success)
            {
                // エスケープ（シングルクォート2個）を1個に戻す
                scriptPath = match.Groups[1].Value.Replace("''", "'");
                logPath = match.Groups[2].Value.Replace("''", "'");
            }
            else
            {
                var fileMatch = FileArgumentRegex().Match(arguments);
                if (fileMatch.Success)
                {
                    scriptPath = fileMatch.Groups[1].Value;
                }
            }
        }

        public void RegisterTask(
            string taskName, 
            string scriptPath, 
            TriggerType triggerType, 
            DateTime? startDateTime, 
            List<DaysOfTheWeek> weeklyDays,
            double? repeatIntervalMinutes,
            bool runAsCurrentUser,
            string? specificUser,
            string? specificPassword,
            bool runWithHighest)
        {
            using (var ts = new TaskService())
            {
                using (var folder = GetOrCreateFolder(ts))
                {
                    // 既存の同名タスクがあれば一旦削除
                    try
                    {
                        folder.DeleteTask(taskName, false);
                    }
                    catch { }

                    using (var td = ts.NewTask())
                    {
                        td.RegistrationInfo.Description = "PsScheduleHelperによって自動生成されたタスク";

                        // プリンシパル（管理者権限設定）
                        td.Principal.RunLevel = runWithHighest ? TaskRunLevel.Highest : TaskRunLevel.LUA;

                        // 実行ユーザー設定
                        if (runAsCurrentUser)
                        {
                            td.Principal.LogonType = TaskLogonType.InteractiveToken;
                        }
                        else
                        {
                            td.Principal.LogonType = TaskLogonType.Password;
                        }

                        // 設定
                        td.Settings.MultipleInstances = TaskInstancesPolicy.IgnoreNew; // 新規起動を無視
                        td.Settings.DisallowStartIfOnBatteries = false;
                        td.Settings.StopIfGoingOnBatteries = false;

                        // アクションの設定
                        var logDir = GetDefaultLogDirectory();
                        var logPath = Path.Combine(logDir, $"{taskName}.log");

                        // スクリプトのあるフォルダを開始フォルダに設定
                        var scriptDir = Path.GetDirectoryName(scriptPath) ?? Path.GetPathRoot(scriptPath);

                        // PowerShellの引数エスケープ（シングルクォート）の対策
                        var escapedScriptPath = scriptPath.Replace("'", "''");
                        var escapedLogPath = logPath.Replace("'", "''");

                        var args = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"& {{ & '{escapedScriptPath}' *> '{escapedLogPath}' }}\"";
                        var action = new ExecAction("powershell.exe", args, scriptDir);
                        td.Actions.Add(action);

                        // トリガー設定
                        var start = startDateTime ?? DateTime.Now;
                        switch (triggerType)
                        {
                            case TriggerType.Immediate:
                                var timeTrigger = new TimeTrigger();
                                timeTrigger.StartBoundary = DateTime.Now.AddSeconds(2);
                                td.Triggers.Add(timeTrigger);
                                break;
                            case TriggerType.Logon:
                                td.Triggers.Add(new LogonTrigger());
                                break;
                            case TriggerType.Daily:
                                var dailyTrigger = new DailyTrigger { StartBoundary = start };
                                if (repeatIntervalMinutes.HasValue && repeatIntervalMinutes.Value > 0)
                                {
                                    dailyTrigger.Repetition.Interval = TimeSpan.FromMinutes(repeatIntervalMinutes.Value);
                                }
                                td.Triggers.Add(dailyTrigger);
                                break;
                            case TriggerType.Weekly:
                                var weeklyTrigger = new WeeklyTrigger { StartBoundary = start };
                                if (weeklyDays != null && weeklyDays.Count > 0)
                                {
                                    DaysOfTheWeek combinedDays = 0;
                                    foreach (var d in weeklyDays) combinedDays |= d;
                                    weeklyTrigger.DaysOfWeek = combinedDays;
                                }
                                else
                                {
                                    weeklyTrigger.DaysOfWeek = (DaysOfTheWeek)Enum.Parse(typeof(DaysOfTheWeek), start.DayOfWeek.ToString());
                                }
                                if (repeatIntervalMinutes.HasValue && repeatIntervalMinutes.Value > 0)
                                {
                                    weeklyTrigger.Repetition.Interval = TimeSpan.FromMinutes(repeatIntervalMinutes.Value);
                                }
                                td.Triggers.Add(weeklyTrigger);
                                break;
                            case TriggerType.Repetition:
                                var repTrigger = new TimeTrigger { StartBoundary = start };
                                if (repeatIntervalMinutes.HasValue && repeatIntervalMinutes.Value > 0)
                                {
                                    repTrigger.Repetition.Interval = TimeSpan.FromMinutes(repeatIntervalMinutes.Value);
                                }
                                td.Triggers.Add(repTrigger);
                                break;
                        }

                        // タスク登録
                        if (runAsCurrentUser)
                        {
                            folder.RegisterTaskDefinition(taskName, td);
                        }
                        else
                        {
                            folder.RegisterTaskDefinition(taskName, td, TaskCreation.CreateOrUpdate, specificUser, specificPassword, TaskLogonType.Password);
                        }
                    }
                }
            }
        }

        public void DeleteTask(string taskName)
        {
            using (var ts = new TaskService())
            {
                using (var folder = ts.RootFolder.SubFolders.FirstOrDefault(f => f.Name.Equals(TaskFolderName, StringComparison.OrdinalIgnoreCase)))
                {
                    folder?.DeleteTask(taskName, false);
                }
            }
        }

        public void RunTask(string taskName)
        {
            using (var ts = new TaskService())
            {
                using (var folder = ts.RootFolder.SubFolders.FirstOrDefault(f => f.Name.Equals(TaskFolderName, StringComparison.OrdinalIgnoreCase)))
                {
                    if (folder != null)
                    {
                        using (var task = folder.Tasks.FirstOrDefault(t => t.Name.Equals(taskName, StringComparison.OrdinalIgnoreCase)))
                        {
                            task?.Run();
                        }
                    }
                }
            }
        }
    }
}
