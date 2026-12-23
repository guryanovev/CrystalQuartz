namespace CrystalQuartz.Core.Quartz4.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Threading.Tasks;
    using CrystalQuartz.Core.Contracts;
    using CrystalQuartz.Core.Services.ExceptionTraversing;
    using CrystalQuartz.Core.Services.JobResultAnalysing;
    using Microsoft.Data.Sqlite;
    using Quartz;

    public static class TestSchedulers
    {
        public static ValueTask<IScheduler> CreateInMemory()
        {
            return QuartzSchedulerBuilder
                .Create()
                .BuildScheduler();
        }

        public static ValueTask<IScheduler> CreatePersistent(string databasePath)
        {
            return QuartzSchedulerBuilder
                .Create(q => q.UsePersistentStore(store =>
                {
                    store.UseSqlite(SqliteFactory.Instance, "Data Source=" + databasePath + ";Pooling=False");
                    store.UseSystemTextJsonSerializer();
                    store.ProvisionSchema();
                }))
                .BuildScheduler();
        }

        public static IJobDetail Job(string name, string group = "DEFAULT")
        {
            return JobBuilder.Create<TestJob>().WithIdentity(name, group).Build();
        }

        /// <summary>
        /// A trigger that does not fire while the test is running.
        /// </summary>
        public static ITrigger Trigger(string name, string group = "DEFAULT")
        {
            return TriggerBuilder.Create()
                .WithIdentity(name, group)
                .StartAt(DateTimeOffset.UtcNow.AddDays(1))
                .WithSimpleSchedule(x => x.WithInterval(TimeSpan.FromMinutes(1)).RepeatForever())
                .Build();
        }

        public static Options Options(bool extractErrors = false)
        {
            return new Options(
                TimeSpan.FromMinutes(60),
                new Dictionary<int, Func<ISchedulerEngine>>(),
                false,
                string.Empty,
                string.Empty,
                null!,
                extractErrors,
                false,
                new NoopExceptionTransformer(),
                new DictionaryJobResultAnalyzer(null, null, null),
                null!,
                Array.Empty<Type>(),
                null!,
                false);
        }

        public static async Task WaitFor(Func<Task<bool>> condition)
        {
            var stopwatch = Stopwatch.StartNew();
            while (!await condition())
            {
                if (stopwatch.Elapsed > TimeSpan.FromSeconds(10))
                {
                    throw new TimeoutException("Condition has not been met in time");
                }

                await Task.Delay(10);
            }
        }
    }
}