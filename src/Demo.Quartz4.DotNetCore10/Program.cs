using System;

namespace Demo.Quartz4.DotNetCore10
{
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using CrystalQuartz.AspNetCore;
    using Microsoft.AspNetCore.Builder;
    using Microsoft.Extensions.DependencyInjection;
    using Quartz;

    class Program
    {
        static async Task Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            builder.Services.AddQuartz();
            builder.Services.AddQuartzHostedService();

            var app = builder.Build();

            var schedulerFactory = app.Services.GetRequiredService<ISchedulerFactory>();
            var scheduler = await schedulerFactory.GetScheduler();

            await ScheduleJobs(scheduler);

            app.UseCrystalQuartz(() => scheduler);

            // The hosted service starts the scheduler when the application starts.
            await app.RunAsync();
        }

        private static async Task ScheduleJobs(IScheduler scheduler)
        {
            // simple trigger, fires every minute
            var jobDetail = JobBuilder.Create<HelloJob>()
                .WithIdentity("myJob")
                .StoreDurably()
                .Build();

            var trigger = TriggerBuilder.Create()
                .WithIdentity("myTrigger")
                .StartNow()
                .WithSimpleSchedule(x => x.WithInterval(TimeSpan.FromMinutes(1)).RepeatForever())
                .Build();

            await scheduler.ScheduleJob(jobDetail, trigger);

            // one job with two simple triggers, one of them is paused
            var jobDetail2 = JobBuilder.Create<HelloJob>()
                .WithIdentity("myJob2")
                .Build();

            var trigger2 = TriggerBuilder.Create()
                .WithIdentity("myTrigger2")
                .StartNow()
                .WithSimpleSchedule(x => x.WithInterval(TimeSpan.FromMinutes(3)).RepeatForever())
                .Build();

            await scheduler.ScheduleJob(jobDetail2, trigger2);

            var trigger3 = TriggerBuilder.Create()
                .WithIdentity("myTrigger3")
                .ForJob(jobDetail2)
                .StartNow()
                .WithSimpleSchedule(x => x.WithInterval(TimeSpan.FromSeconds(100)).RepeatForever())
                .Build();

            await scheduler.ScheduleJob(trigger3);

            // paused job with job data map, simple and cron triggers
            var jobDetail4 = JobBuilder.Create<HelloJob>()
                .WithIdentity("myJob4", "MyOwnGroup")
                .Build();

            jobDetail4.JobDataMap.Add("key1", "value1");
            jobDetail4.JobDataMap.Add("key2", "value2");
            jobDetail4.JobDataMap.Add("key3", 1L);
            jobDetail4.JobDataMap.Add("key4", 1d);
            jobDetail4.JobDataMap.Add("key5", new[]
            {
                "Test1",
                "Test2",
                "Test3"
            });
            jobDetail4.JobDataMap.Add("key6", new { FirstName = "John", LastName = "Smith", BirthDate = new DateTime(2011, 03, 08) });

            var trigger4 = TriggerBuilder.Create()
                .WithIdentity("myTrigger4", jobDetail4.Key.Group)
                .StartNow()
                .WithSimpleSchedule(x => x.WithInterval(TimeSpan.FromMinutes(1)).RepeatForever())
                .Build();

            var trigger5 = TriggerBuilder.Create()
                .WithIdentity("myTrigger5", jobDetail4.Key.Group)
                .StartNow()
                .WithCronSchedule("0 0/5 * * * ?")
                .Build();

            await scheduler.ScheduleJob(jobDetail4, new List<ITrigger> { trigger4, trigger5 }.AsReadOnly());

            // running cron trigger
            var jobDetail6 = JobBuilder.Create<HelloJob>()
                .WithIdentity("myCronJob")
                .Build();

            var trigger6 = TriggerBuilder.Create()
                .WithIdentity("myCronTrigger")
                .WithCronSchedule("0/30 * * * * ?")
                .Build();

            await scheduler.ScheduleJob(jobDetail6, trigger6);

            // failing job, its runs are red on the timeline
            var failingJob = JobBuilder.Create<FailingJob>()
                .WithIdentity("myFailingJob")
                .Build();

            var failingTrigger = TriggerBuilder.Create()
                .WithIdentity("myFailingTrigger")
                .StartNow()
                .WithSimpleSchedule(x => x.WithInterval(TimeSpan.FromSeconds(45)).RepeatForever())
                .Build();

            await scheduler.ScheduleJob(failingJob, failingTrigger);

            await scheduler.PauseJob(new JobKey("myJob4", "MyOwnGroup"));
            await scheduler.PauseTrigger(new TriggerKey("myTrigger3"));
        }

        public class HelloJob : IJob
        {
            public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
            {
                Console.WriteLine("Hello, CrystalQuartz!");

                foreach (var item in context.MergedJobDataMap)
                {
                    Console.WriteLine(item.Key + ": " + item.Value + " (" + item.Value?.GetType() + ")");
                }

                await Task.Delay(TimeSpan.FromSeconds(Random.Shared.Next(5, 15)), cancellationToken);
            }
        }

        public class FailingJob : IJob
        {
            public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
            {
                throw new InvalidOperationException("This job always fails.");
            }
        }
    }
}
