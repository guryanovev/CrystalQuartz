namespace CrystalQuartz.Core.Quartz4.Tests.Stubs
{
    using System;
    using System.Threading;
    using Quartz;

    public class JobExecutionContextStub : IJobExecutionContext
    {
        public IScheduler Scheduler { get; set; } = null!;

        public ITrigger Trigger { get; set; } = null!;

        public ICalendar? Calendar { get; set; }

        public bool Recovering { get; set; }

        public TriggerKey? RecoveringTriggerKey { get; set; }

        public int RefireCount { get; set; }

        public int RetryAttempt { get; set; }

        public JobDataMap MergedJobDataMap { get; set; } = null!;

        public IJobDetail JobDetail { get; set; } = null!;

        public IJob JobInstance { get; set; } = null!;

        public DateTimeOffset FireTimeUtc { get; set; }

        public DateTimeOffset? ScheduledFireTimeUtc { get; set; }

        public DateTimeOffset? PreviousFireTimeUtc { get; set; }

        public DateTimeOffset? NextFireTimeUtc { get; set; }

        public string FireInstanceId { get; set; } = string.Empty;

        public object? Result { get; set; }

        public TimeSpan JobRunTime { get; set; }

        public CancellationToken CancellationToken { get; set; }
    }
}