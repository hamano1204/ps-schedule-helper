namespace PsScheduleHelper
{
    public enum TriggerType
    {
        Immediate,
        Logon,
        Daily,
        Weekly,
        Repetition
    }

    public static class TriggerTypeExtensions
    {
        public static string ToDisplayName(this TriggerType type)
        {
            return type switch
            {
                TriggerType.Immediate => "即時",
                TriggerType.Logon => "ログオン時",
                TriggerType.Daily => "毎日",
                TriggerType.Weekly => "毎週",
                TriggerType.Repetition => "繰り返し",
                _ => "不明"
            };
        }

        public static TriggerType FromDisplayName(string displayName)
        {
            return displayName switch
            {
                "即時" => TriggerType.Immediate,
                "ログオン時" => TriggerType.Logon,
                "毎日" => TriggerType.Daily,
                "毎週" => TriggerType.Weekly,
                "繰り返し" => TriggerType.Repetition,
                _ => TriggerType.Immediate
            };
        }
    }
}
