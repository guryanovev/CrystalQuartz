namespace CrystalQuartz.Core.Quartz4
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using CrystalQuartz.Core.Contracts;
    using CrystalQuartz.Core.Domain.Events;
    using CrystalQuartz.Core.Utils;
    using Quartz;

    // All the listener methods have default implementations since Quartz 4, so the
    // compiler does not complain if a signature here gets out of sync with Quartz.
    internal class Quartz4SchedulerEventSource : ISchedulerEventSource, ITriggerListener, IJobListener
    {
        private readonly bool _handleJobInsteadOfTriggerForCompletion;

        public Quartz4SchedulerEventSource(bool handleJobInsteadOfTriggerForCompletion)
        {
            _handleJobInsteadOfTriggerForCompletion = handleJobInsteadOfTriggerForCompletion;
        }

        public event EventHandler<SchedulerEventArgs>? EventEmitted;

        public string Name => "CrystalQuartzTriggersListener";

        public ValueTask JobToBeExecuted(IJobExecutionContext context, CancellationToken cancellationToken = default)
        {
            return default;
        }

        public ValueTask JobExecutionVetoed(IJobExecutionContext context, CancellationToken cancellationToken = default)
        {
            return default;
        }

        public ValueTask JobWasExecuted(IJobExecutionContext context, JobExecutionException? jobException, CancellationToken cancellationToken = default)
        {
            if (_handleJobInsteadOfTriggerForCompletion)
            {
                // According to Quartz.NET recommendations we should make sure
                // listeners never throw any exceptions because that could
                // cause issues at a global Scheduler scope.
                try
                {
                    OnEventEmitted(new RawSchedulerEvent(
                        SchedulerEventScope.Trigger,
                        SchedulerEventType.Complete,
                        context.Trigger.Key.ToString(),
                        context.FireInstanceId,
                        jobException.Unwrap<JobExecutionException>().Unwrap<SchedulerException>(),
                        context.Result));
                }
                catch
                {
                    // just ignore this
                }
            }

            return default;
        }

        public ValueTask TriggerFired(ITrigger trigger, IJobExecutionContext context, CancellationToken cancellationToken = default)
        {
            // According to Quartz.NET recommendations we should make sure
            // listeners never throw any exceptions because that could
            // cause issues at a global Scheduler scope.
            try
            {
                OnEventEmitted(new RawSchedulerEvent(
                    SchedulerEventScope.Trigger,
                    SchedulerEventType.Fired,
                    context.Trigger.Key.ToString(),
                    context.FireInstanceId));
            }
            catch
            {
                // just ignore this
            }

            return default;
        }

        public ValueTask<bool> VetoJobExecution(ITrigger trigger, IJobExecutionContext context, CancellationToken cancellationToken = default)
        {
            return new ValueTask<bool>(false);
        }

        public ValueTask TriggerMisfired(ITrigger trigger, IScheduler scheduler, CancellationToken cancellationToken = default)
        {
            return default;
        }

        public ValueTask TriggerComplete(ITrigger trigger, IJobExecutionContext context, SchedulerInstruction triggerInstructionCode, CancellationToken cancellationToken = default)
        {
            // Note that we do not have access to job exception in TriggerComplete
            if (!_handleJobInsteadOfTriggerForCompletion)
            {
                // According to Quartz.NET recommendations we should make sure
                // listeners never throw any exceptions because that could
                // cause issues at a global Scheduler scope.
                try
                {
                    OnEventEmitted(new RawSchedulerEvent(
                        SchedulerEventScope.Trigger,
                        SchedulerEventType.Complete,
                        context.Trigger.Key.ToString(),
                        context.FireInstanceId,
                        null,
                        context.Result));
                }
                catch
                {
                    // just ignore this
                }
            }

            return default;
        }

        private void OnEventEmitted(RawSchedulerEvent payload)
        {
            EventEmitted?.Invoke(this, new SchedulerEventArgs(payload));
        }
    }
}