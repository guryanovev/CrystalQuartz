namespace CrystalQuartz.Core.Quartz4
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading.Tasks;
    using CrystalQuartz.Core.Contracts;
    using CrystalQuartz.Core.Domain;
    using CrystalQuartz.Core.Domain.Activities;
    using CrystalQuartz.Core.Utils;
    using Quartz;
    using QuartzStatus = Quartz.SchedulerStatus;
    using SchedulerStatus = CrystalQuartz.Core.Domain.SchedulerStatus;

    internal class Quartz4SchedulerClerk : ISchedulerClerk
    {
        private static readonly TriggerTypeExtractor TriggerTypeExtractor = new TriggerTypeExtractor();

        private readonly IScheduler _scheduler;

        public Quartz4SchedulerClerk(IScheduler scheduler)
        {
            _scheduler = scheduler;
        }

        public async Task<SchedulerData> GetSchedulerData()
        {
            IScheduler scheduler = _scheduler;
            SchedulerMetadata metadata = await scheduler.GetMetadata();

            IList<JobKey> jobKeys = new List<JobKey>();
            IList<JobGroupData> jobGroups = new List<JobGroupData>();
            IList<ExecutingJobInfo> inProgressJobs = new List<ExecutingJobInfo>();

            if (!IsShutdown(metadata))
            {
                jobKeys = (await GetJobs(scheduler, metadata)).Select(x => x.Key).Distinct().ToList();
                jobGroups = await GetJobGroups(scheduler, metadata, jobKeys);
                inProgressJobs = await GetInProgressJobs(scheduler, metadata);
            }

            return new SchedulerData
            {
                Name = metadata.SchedulerName,
                InstanceId = metadata.SchedulerInstanceId,
                JobGroups = jobGroups,
                Status = GetSchedulerStatus(metadata, jobKeys.Count),
                JobsExecuted = metadata.JobsExecuted,
                JobsTotal = jobKeys.Count,
                RunningSince = metadata.RunningSince.ToDateTime(),
                InProgress = inProgressJobs,
            };
        }

        public async Task<JobDetailsData?> GetJobDetailsData(string name, string group)
        {
            var scheduler = _scheduler;
            if (IsShutdown(await scheduler.GetMetadata()))
            {
                return null;
            }

            IJobDetail? job;

            try
            {
                job = await scheduler.GetJobDetail(KeyFactory.CreateJobKey(name, group));
            }
            catch (Exception)
            {
                // GetJobDetail method throws exceptions if the job data could not
                // be read, or, for a remote scheduler, if JobType requires an
                // external assembly to be referenced.
                // see https://github.com/guryanovev/CrystalQuartz/issues/16 for details
                return new JobDetailsData(null, null);
            }

            if (job == null)
            {
                return null;
            }

            return new JobDetailsData(
                GetJobDetails(job),
                ToDictionary(job.JobDataMap));
        }

        public async Task<SchedulerDetails> GetSchedulerDetails()
        {
            SchedulerMetadata metadata = await _scheduler.GetMetadata();

            return new SchedulerDetails
            {
                InStandbyMode = metadata.Status is QuartzStatus.Created or QuartzStatus.Standby or QuartzStatus.ShuttingDown,
                JobStoreClustered = metadata.JobStoreClustered,
                JobStoreSupportsPersistence = metadata.JobStorePersistent,
                JobStoreType = FindType(metadata.JobStoreTypeName)!,
                NumberOfJobsExecuted = metadata.JobsExecuted,
                RunningSince = metadata.RunningSince.ToUnixTicks(),
                SchedulerInstanceId = metadata.SchedulerInstanceId,
                SchedulerName = metadata.SchedulerName,
                SchedulerRemote = metadata.IsProxy,
                SchedulerType = FindType(metadata.SchedulerTypeName)!,
                Shutdown = metadata.Status == QuartzStatus.Shutdown,

                // The same as in Quartz 3: the scheduler has been started at least once.
                Started = metadata.RunningSince.HasValue,
                ThreadPoolSize = metadata.ThreadPoolSize,
                ThreadPoolType = FindType(metadata.ThreadPoolTypeName)!,
                Version = metadata.Version,
            };
        }

        public async Task<TriggerDetailsData?> GetTriggerDetailsData(string name, string group)
        {
            var scheduler = _scheduler;
            if (IsShutdown(await scheduler.GetMetadata()))
            {
                return null;
            }

            ITrigger? trigger = await scheduler.GetTrigger(KeyFactory.CreateTriggerKey(name, group));
            if (trigger == null)
            {
                return null;
            }

            return new TriggerDetailsData
            {
                PrimaryTriggerData = GetTriggerData(trigger, await scheduler.GetTriggerState(trigger.Key)),
                SecondaryTriggerData = GetTriggerSecondaryData(trigger),
                JobDataMap = ToDictionary(trigger.JobDataMap),
            };
        }

        public async Task<IEnumerable<Type>> GetScheduledJobTypes()
        {
            var scheduler = _scheduler;
            SchedulerMetadata metadata = await scheduler.GetMetadata();
            if (IsShutdown(metadata))
            {
                return Type.EmptyTypes;
            }

            IList<Type> result = new List<Type>();

            // One job per type is enough, no need to load details of all the jobs.
            foreach (JobHeader job in (await GetJobs(scheduler, metadata)).DistinctBy(x => x.JobTypeName))
            {
                Type? jobType;

                try
                {
                    jobType = ResolveJobType(await scheduler.GetJobDetail(job.Key));
                }
                catch (Exception)
                {
                    // An unreadable job should not affect other job types,
                    // see the comment in GetJobDetailsData.
                    continue;
                }

                if (jobType != null)
                {
                    result.Add(jobType);
                }
            }

            return result;
        }

        private static TriggerSecondaryData GetTriggerSecondaryData(ITrigger trigger)
        {
            return new TriggerSecondaryData
            {
                Description = trigger.Description!,
                Priority = trigger.Priority,
                MisfireInstruction = trigger.MisfireInstructionCode,
            };
        }

        /// <summary>
        /// A scheduler that is shutting down can not be started again
        /// and refuses all the queries, just as the one that is already down.
        /// </summary>
        private static bool IsShutdown(SchedulerMetadata metadata)
        {
            return metadata.Status is QuartzStatus.ShuttingDown or QuartzStatus.Shutdown;
        }

        private static SchedulerStatus GetSchedulerStatus(SchedulerMetadata metadata, int jobsCount)
        {
            if (IsShutdown(metadata))
            {
                return SchedulerStatus.Shutdown;
            }

            if (jobsCount == 0)
            {
                return SchedulerStatus.Empty;
            }

            return metadata.Status == QuartzStatus.Running
                ? SchedulerStatus.Started
                : SchedulerStatus.Ready;
        }

        private static ActivityStatus GetTriggerStatus(TriggerState state)
        {
            switch (state)
            {
                case TriggerState.Paused:
                    return ActivityStatus.Paused;
                case TriggerState.Complete:
                    return ActivityStatus.Complete;
                default:
                    return ActivityStatus.Active;
            }
        }

        private static async Task<IList<ExecutingJobInfo>> GetInProgressJobs(IScheduler scheduler, SchedulerMetadata metadata)
        {
            // A persistent store lists what is running at all the cluster nodes, but
            // the events we listen to are always local, so we need the current node only.
            if (metadata.IsProxy || metadata.LocalExecutingJobs == 0)
            {
                return new List<ExecutingJobInfo>();
            }

            IList<FireInstance> fireInstances = await GetAll(
                metadata,
                (skip, take) => scheduler.QueryFireInstances(new FireInstanceQuery
                {
                    SchedulerInstanceId = metadata.SchedulerInstanceId,
                    Skip = skip,
                    Take = take,
                }));

            return fireInstances
                .Select(x => new ExecutingJobInfo
                {
                    UniqueTriggerKey = x.TriggerKey.ToString(),
                    FireInstanceId = x.FireInstanceId,
                })
                .ToList();
        }

        private static Task<IList<JobHeader>> GetJobs(IScheduler scheduler, SchedulerMetadata metadata)
        {
            return GetAll(
                metadata,
                (skip, take) => scheduler.QueryJobs(new JobQuery { Skip = skip, Take = take }));
        }

        private static async Task<IList<JobGroupData>> GetJobGroups(IScheduler scheduler, SchedulerMetadata metadata, IList<JobKey> jobKeys)
        {
            ILookup<JobKey, TriggerData> triggersByJob = await GetTriggersByJob(scheduler, metadata);

            return jobKeys
                .GroupBy(x => x.Group)
                .Select(group => new JobGroupData(
                    group.Key,
                    group.Select(x => new JobData(x.Name, x.Group, triggersByJob[x].ToList())).ToList()))
                .ToList();
        }

        private static async Task<ILookup<JobKey, TriggerData>> GetTriggersByJob(IScheduler scheduler, SchedulerMetadata metadata)
        {
            IList<TriggerHeader> headers = await GetAll(
                metadata,
                (skip, take) => scheduler.QueryTriggers(new TriggerQuery { Skip = skip, Take = take }));

            var states = new Dictionary<TriggerKey, TriggerState>();

            // A trigger could be listed twice (see GetAll), the last state wins.
            foreach (TriggerHeader header in headers)
            {
                states[header.Key] = header.State;
            }

            var triggers = new List<ITrigger>(headers.Count);

            // Headers do not contain schedule details, so we have to load the triggers as well.
            foreach (TriggerKey[] keys in states.Keys.Chunk(GetPageSize(metadata)))
            {
                triggers.AddRange(await scheduler.GetTriggers(keys));
            }

            return triggers.ToLookup(x => x.JobKey, x => GetTriggerData(x, states[x.Key]));
        }

        /// <summary>
        /// Loads all the items matching the query, no matter how many pages it takes.
        /// An item could appear twice if something has been changed between the pages.
        /// </summary>
        private static async Task<IList<T>> GetAll<T>(SchedulerMetadata metadata, Func<int, int, ValueTask<PagedResult<T>>> query)
        {
            int pageSize = GetPageSize(metadata);
            var result = new List<T>();
            PagedResult<T> page;

            do
            {
                page = await query(result.Count, pageSize);
                result.AddRange(page.Items);
            }
            while (page.HasMore && page.Items.Count > 0);

            return result;
        }

        /// <summary>
        /// A local scheduler returns everything at once, so we get a consistent list.
        /// A server behind a proxy may limit the page size, and the proxy
        /// throws if there are more items than it is allowed to return.
        /// </summary>
        private static int GetPageSize(SchedulerMetadata metadata)
        {
            return metadata.IsProxy ? PagedQuery.DefaultTake : PagedQuery.All;
        }

        private static TriggerData GetTriggerData(ITrigger trigger, TriggerState state)
        {
            return new TriggerData(
                trigger.Key.ToString(),
                trigger.Key.Group,
                trigger.Key.Name,
                GetTriggerStatus(state),
                trigger.StartTimeUtc.ToUnixTicks(),
                trigger.EndTimeUtc.ToUnixTicks(),
                trigger.NextFireTimeUtc.ToUnixTicks(),
                trigger.PreviousFireTimeUtc.ToUnixTicks(),
                TriggerTypeExtractor.GetFor(trigger));
        }

        private static JobDetails GetJobDetails(IJobDetail job)
        {
            return new JobDetails
            {
                ConcurrentExecutionDisallowed = job.ConcurrentExecutionDisallowed,
                Description = job.Description,
                Durable = job.Durable,
                JobType = ResolveJobType(job)!,
                PersistJobDataAfterExecution = job.PersistJobDataAfterExecution,
                RequestsRecovery = job.RequestsRecovery,
            };
        }

        /// <summary>
        /// Quartz 4 resolves job types lazily, so we can get details of
        /// a job even if its type is not available in the current process.
        /// </summary>
        private static Type? ResolveJobType(IJobDetail? job)
        {
            try
            {
                return job != null && job.JobType.TryResolve(out Type? result) ? result : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Quartz 4 provides type names only. A type used by a remote
        /// scheduler is not necessarily available in the current process.
        /// </summary>
        private static Type? FindType(string typeName)
        {
            try
            {
                return Type.GetType(typeName, false);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static IDictionary<string, object> ToDictionary(JobDataMap jobDataMap)
        {
            return jobDataMap.ToDictionary(x => x.Key, x => x.Value!);
        }
    }
}