[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("CrystalQuartz.Core.Quartz4.Tests")]

namespace CrystalQuartz.Core.Quartz4
{
    using System;
    using System.Runtime.CompilerServices;
    using System.Threading.Tasks;
    using CrystalQuartz.Core.Contracts;
    using Quartz;

    public class Quartz4SchedulerEngine : ISchedulerEngine
    {
        // ISchedulerFactory.GetScheduler() returns a ValueTask, which must not be
        // awaited more than once, but the host initializer keeps the boxed instance
        // and passes it here again if the previous initialization attempt failed.
        // So we convert each boxed instance to a regular Task exactly once.
        private static readonly ConditionalWeakTable<object, Task<object?>> ConvertedValueTasks =
            new ConditionalWeakTable<object, Task<object?>>();

        public async Task<SchedulerServices> CreateServices(object schedulerInstance, Options options)
        {
            IScheduler? scheduler = await UnwrapScheduler(schedulerInstance) as IScheduler;

            if (scheduler == null)
            {
                throw new Exception("An instance of Quartz 4 Scheduler expected");
            }

            // This call also makes sure that a lazy scheduler injected from the DI
            // container gets created, its properties are not available before that.
            SchedulerMetadata metadata = await scheduler.GetMetadata();

            return new SchedulerServices(
                new Quartz4SchedulerClerk(scheduler),
                new Quartz4SchedulerCommander(scheduler),
                CreateEventSource(scheduler, metadata, options));
        }

        public Task<object> CreateStandardRemoteScheduler(string url)
        {
            return Task.FromException<object>(new NotSupportedException(
                "Could not connect to the remote scheduler at '" + url + "': Quartz.NET 4 does not support .NET Remoting. " +
                "To manage a remote scheduler, expose it with the Quartz HTTP API and pass an HttpScheduler instance (Quartz.HttpClient package) to CrystalQuartz."));
        }

        private static async Task<object?> UnwrapScheduler(object? schedulerInstance)
        {
            switch (schedulerInstance)
            {
                case ValueTask<IScheduler> _:
                    return await ConvertedValueTasks.GetValue(
                        schedulerInstance,
                        boxed => ToTask((ValueTask<IScheduler>)boxed));

                case Task<IScheduler> taskOfScheduler:
                    return await taskOfScheduler;

                case Task<object> taskOfObject:
                    return await taskOfObject;

                default:
                    return schedulerInstance;
            }
        }

        private static async Task<object?> ToTask(ValueTask<IScheduler> valueTask)
        {
            return await valueTask;
        }

        private static ISchedulerEventSource? CreateEventSource(IScheduler scheduler, SchedulerMetadata metadata, Options options)
        {
            // Listeners run in the scheduler's own process, so there
            // is no way to get events from a remote scheduler.
            if (metadata.IsProxy)
            {
                return null;
            }

            var result = new Quartz4SchedulerEventSource(options.ExtractErrorsFromUnhandledExceptions);
            scheduler.ListenerManager.AddTriggerListener(result);

            if (options.ExtractErrorsFromUnhandledExceptions)
            {
                scheduler.ListenerManager.AddJobListener(result);
            }

            return result;
        }
    }
}