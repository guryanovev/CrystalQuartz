namespace CrystalQuartz.Core.Quartz4
{
    using Quartz;

    /// <summary>
    /// Quartz 3 used to treat <c>null</c> group as the default one,
    /// Quartz 4 throws <see cref="System.ArgumentNullException"/> instead.
    /// </summary>
    internal static class KeyFactory
    {
        public static JobKey CreateJobKey(string name, string? group)
        {
            return new JobKey(name, group ?? JobKey.DefaultGroup);
        }

        public static TriggerKey CreateTriggerKey(string name, string? group)
        {
            return new TriggerKey(name, group ?? TriggerKey.DefaultGroup);
        }
    }
}