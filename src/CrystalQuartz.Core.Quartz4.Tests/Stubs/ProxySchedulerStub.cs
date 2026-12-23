namespace CrystalQuartz.Core.Quartz4.Tests.Stubs
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using Quartz;
    using Quartz.Impl;

    /// <summary>
    /// Has the same restrictions as HttpScheduler from the Quartz.HttpClient package.
    /// </summary>
    public class ProxySchedulerStub : DelegatingScheduler
    {
        private readonly int _maxPageSize;

        public ProxySchedulerStub(IScheduler scheduler, int maxPageSize = PagedQuery.DefaultTake)
            : base(scheduler)
        {
            _maxPageSize = maxPageSize;
        }

        public override IListenerManager ListenerManager => throw new NotSupportedException();

        public override SchedulerContext Context => throw new NotSupportedException();

        public override SchedulerStatus Status => throw new InvalidOperationException("Causes a blocking request");

        public override string SchedulerInstanceId => throw new InvalidOperationException("Causes a blocking request");

        public override async ValueTask<SchedulerMetadata> GetMetadata(CancellationToken cancellationToken = default)
        {
            return await base.GetMetadata(cancellationToken) with
            {
                IsProxy = true,
                JobStoreTypeName = "Remote.JobStore, RemoteAssembly",
            };
        }

        public override async ValueTask<PagedResult<JobHeader>> QueryJobs(JobQuery query, CancellationToken cancellationToken = default)
        {
            return Verify(query, await base.QueryJobs(query with { Take = GetTake(query) }, cancellationToken));
        }

        public override async ValueTask<PagedResult<TriggerHeader>> QueryTriggers(TriggerQuery query, CancellationToken cancellationToken = default)
        {
            return Verify(query, await base.QueryTriggers(query with { Take = GetTake(query) }, cancellationToken));
        }

        private int GetTake(PagedQuery query)
        {
            if (query.Take == PagedQuery.All)
            {
                return _maxPageSize;
            }

            if (query.Take > _maxPageSize)
            {
                throw new InvalidOperationException("The server refuses to return a page of this size");
            }

            return query.Take;
        }

        private static PagedResult<T> Verify<T>(PagedQuery query, PagedResult<T> result)
        {
            if (query.Take == PagedQuery.All && result.HasMore)
            {
                throw new InvalidOperationException("The server answered a bounded page");
            }

            return result;
        }
    }
}