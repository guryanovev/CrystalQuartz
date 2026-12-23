namespace CrystalQuartz.Core.Quartz4.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading.Tasks;
    using CrystalQuartz.Core.Domain;
    using CrystalQuartz.Core.Domain.Activities;
    using CrystalQuartz.Core.Domain.TriggerTypes;
    using CrystalQuartz.Core.Quartz4.Tests.Stubs;
    using NUnit.Framework;
    using Quartz;
    using SchedulerStatus = CrystalQuartz.Core.Domain.SchedulerStatus;

    [TestFixture(false)]
    [TestFixture(true)]
    public class Quartz4SchedulerClerkTests
    {
        private readonly bool _persistent;

        private string _databasePath = string.Empty;
        private IScheduler _scheduler = null!;
        private Quartz4SchedulerClerk _clerk = null!;

        public Quartz4SchedulerClerkTests(bool persistent)
        {
            _persistent = persistent;
        }

        [SetUp]
        public async Task SetUp()
        {
            _databasePath = Path.Combine(Path.GetTempPath(), "crystal-quartz-" + Guid.NewGuid().ToString("N") + ".db");
            _scheduler = _persistent
                ? await TestSchedulers.CreatePersistent(_databasePath)
                : await TestSchedulers.CreateInMemory();
            _clerk = new Quartz4SchedulerClerk(_scheduler);
        }

        [TearDown]
        public async Task TearDown()
        {
            await _scheduler.Shutdown(true);
            File.Delete(_databasePath);
        }

        [Test]
        public async Task GetScheduledJobTypes_HasScheduledJobs_ShouldReturnList()
        {
            await _scheduler.ScheduleJob(TestSchedulers.Job("job1"), TestSchedulers.Trigger("trigger1"));
            await _scheduler.ScheduleJob(TestSchedulers.Job("job2"), TestSchedulers.Trigger("trigger2"));
            await _scheduler.ScheduleJob(
                JobBuilder.Create<AnotherTestJob>().Build(),
                TestSchedulers.Trigger("trigger3"));

            var result = (await _clerk.GetScheduledJobTypes()).ToArray();

            Assert.That(result, Is.EquivalentTo(new[] { typeof(TestJob), typeof(AnotherTestJob) }));
        }

        [Test]
        public async Task GetScheduledJobTypes_HasUnresolvableJobType_ShouldReturnOthers()
        {
            await AddUnresolvableJob();
            await _scheduler.ScheduleJob(TestSchedulers.Job("job"), TestSchedulers.Trigger("trigger"));

            Assert.That(await _clerk.GetScheduledJobTypes(), Is.EqualTo(new[] { typeof(TestJob) }));
        }

        [Test]
        public async Task GetSchedulerData_NoJobs_ShouldBeEmpty()
        {
            SchedulerData data = await _clerk.GetSchedulerData();

            Assert.That(data.Status, Is.EqualTo(SchedulerStatus.Empty));
            Assert.That(data.Name, Is.EqualTo(_scheduler.SchedulerName));
            Assert.That(data.InstanceId, Is.EqualTo(_scheduler.SchedulerInstanceId));
            Assert.That(data.JobGroups, Is.Empty);
            Assert.That(data.InProgress, Is.Empty);
            Assert.That(data.JobsTotal, Is.EqualTo(0));
            Assert.That(data.RunningSince, Is.Null);
        }

        [Test]
        public async Task GetSchedulerData_ShouldReturnGraph()
        {
            await _scheduler.ScheduleJob(TestSchedulers.Job("job1", "group1"), TestSchedulers.Trigger("trigger1", "triggers"));
            await _scheduler.ScheduleJob(TestSchedulers.Job("job1", "group2"), TestSchedulers.Trigger("trigger2"));
            await _scheduler.ScheduleJob(
                TriggerBuilder.Create()
                    .WithIdentity("trigger3")
                    .ForJob("job1", "group2")
                    .WithCronSchedule("0 0 12 * * ?")
                    .Build());
            await _scheduler.AddJob(
                JobBuilder.Create<TestJob>().WithIdentity("job2", "group2").StoreDurably().Build());
            await _scheduler.PauseTrigger(new TriggerKey("trigger2"));

            SchedulerData data = await _clerk.GetSchedulerData();

            Assert.That(data.JobsTotal, Is.EqualTo(3));
            Assert.That(data.Status, Is.EqualTo(SchedulerStatus.Ready));
            Assert.That(data.JobGroups.Select(x => x.Name), Is.EquivalentTo(new[] { "group1", "group2" }));

            TriggerData trigger1 = data.JobGroups.Single(x => x.Name == "group1").Jobs.Single().Triggers.Single();
            Assert.That(trigger1.UniqueTriggerKey, Is.EqualTo("triggers.trigger1"));
            Assert.That(trigger1.GroupName, Is.EqualTo("triggers"));
            Assert.That(trigger1.Name, Is.EqualTo("trigger1"));
            Assert.That(trigger1.Status, Is.EqualTo(ActivityStatus.Active));
            Assert.That(trigger1.NextFireDate, Is.EqualTo(trigger1.StartDate));
            Assert.That(trigger1.PreviousFireDate, Is.Null);
            Assert.That(trigger1.EndDate, Is.Null);
            Assert.That(((SimpleTriggerType)trigger1.TriggerType).RepeatCount, Is.EqualTo(-1));
            Assert.That(((SimpleTriggerType)trigger1.TriggerType).RepeatInterval, Is.EqualTo(60000));

            JobGroupData group2 = data.JobGroups.Single(x => x.Name == "group2");
            JobData job1 = group2.Jobs.Single(x => x.Name == "job1");
            Assert.That(job1.GroupName, Is.EqualTo("group2"));
            Assert.That(job1.Status, Is.EqualTo(ActivityStatus.Mixed));
            Assert.That(job1.Triggers.Single(x => x.Name == "trigger2").Status, Is.EqualTo(ActivityStatus.Paused));
            Assert.That(
                ((CronTriggerType)job1.Triggers.Single(x => x.Name == "trigger3").TriggerType).CronExpression,
                Is.EqualTo("0 0 12 * * ?"));
            Assert.That(group2.Jobs.Single(x => x.Name == "job2").Triggers, Is.Empty);
        }

        [Test]
        public async Task GetSchedulerData_MoreJobsThanDefaultPageSize_ShouldReturnAll()
        {
            const int count = PagedQuery.DefaultTake + 10;

            await ScheduleJobs(count);

            AssertHasJobs(await _clerk.GetSchedulerData(), count);
        }

        [Test]
        public async Task GetSchedulerData_ProxyWithLimitedPageSize_ShouldReturnAll()
        {
            const int count = (2 * PagedQuery.DefaultTake) + 10;

            await ScheduleJobs(count);

            var clerk = new Quartz4SchedulerClerk(new ProxySchedulerStub(_scheduler));

            AssertHasJobs(await clerk.GetSchedulerData(), count);
        }

        [Test]
        public async Task GetSchedulerData_ShouldFollowLifecycle()
        {
            await _scheduler.ScheduleJob(TestSchedulers.Job("job"), TestSchedulers.Trigger("trigger"));
            Assert.That((await _clerk.GetSchedulerData()).Status, Is.EqualTo(SchedulerStatus.Ready));

            await _scheduler.Start();
            SchedulerData started = await _clerk.GetSchedulerData();
            Assert.That(started.Status, Is.EqualTo(SchedulerStatus.Started));
            Assert.That(started.RunningSince, Is.Not.Null);

            await _scheduler.Standby();
            Assert.That((await _clerk.GetSchedulerData()).Status, Is.EqualTo(SchedulerStatus.Ready));

            await _scheduler.Shutdown();
            Assert.That((await _clerk.GetSchedulerData()).Status, Is.EqualTo(SchedulerStatus.Shutdown));
        }

        [Test]
        public async Task GetSchedulerData_JobIsRunning_ShouldReturnInProgress()
        {
            await _scheduler.Start();
            await _scheduler.ScheduleJob(
                JobBuilder.Create<LongRunningJob>().WithIdentity("job", "jobs").Build(),
                TriggerBuilder.Create().WithIdentity("trigger", "triggers").StartNow().Build());

            await TestSchedulers.WaitFor(async () => (await _clerk.GetSchedulerData()).InProgress.Count > 0);

            SchedulerData data = await _clerk.GetSchedulerData();
            await _scheduler.Interrupt(new JobKey("job", "jobs"));

            Assert.That(data.InProgress.Single().UniqueTriggerKey, Is.EqualTo("triggers.trigger"));
            Assert.That(data.InProgress.Single().FireInstanceId, Is.Not.Empty);
            Assert.That(data.JobGroups.Single().Status, Is.EqualTo(ActivityStatus.Active));

            await TestSchedulers.WaitFor(async () => (await _clerk.GetSchedulerData()).InProgress.Count == 0);
        }

        [Test]
        public async Task SchedulerIsShutdown_ShouldNotThrow()
        {
            await _scheduler.ScheduleJob(TestSchedulers.Job("job"), TestSchedulers.Trigger("trigger"));
            await _scheduler.Start();
            await _scheduler.Shutdown();

            SchedulerData data = await _clerk.GetSchedulerData();
            Assert.That(data.Status, Is.EqualTo(SchedulerStatus.Shutdown));
            Assert.That(data.JobsTotal, Is.EqualTo(0));
            Assert.That(data.JobGroups, Is.Empty);
            Assert.That(data.InProgress, Is.Empty);

            SchedulerDetails details = await _clerk.GetSchedulerDetails();
            Assert.That(details.Shutdown, Is.True);
            Assert.That(details.Started, Is.True);
            Assert.That(details.InStandbyMode, Is.False);

            Assert.That(await _clerk.GetJobDetailsData("job", "DEFAULT"), Is.Null);
            Assert.That(await _clerk.GetTriggerDetailsData("trigger", "DEFAULT"), Is.Null);
            Assert.That(await _clerk.GetScheduledJobTypes(), Is.Empty);
        }

        [Test]
        public async Task GetSchedulerDetails_ShouldReturnDetails()
        {
            SchedulerDetails details = await _clerk.GetSchedulerDetails();

            Assert.That(details.SchedulerName, Is.EqualTo(_scheduler.SchedulerName));
            Assert.That(details.SchedulerInstanceId, Is.EqualTo(_scheduler.SchedulerInstanceId));
            Assert.That(details.InStandbyMode, Is.True);
            Assert.That(details.Started, Is.False);
            Assert.That(details.Shutdown, Is.False);
            Assert.That(details.RunningSince, Is.Null);
            Assert.That(details.SchedulerRemote, Is.False);
            Assert.That(details.JobStoreSupportsPersistence, Is.EqualTo(_persistent));
            Assert.That(details.JobStoreClustered, Is.False);
            Assert.That(details.SchedulerType, Is.EqualTo(_scheduler.GetType()));
            Assert.That(details.JobStoreType.Assembly, Is.EqualTo(typeof(IScheduler).Assembly));
            Assert.That(details.ThreadPoolType.Assembly, Is.EqualTo(typeof(IScheduler).Assembly));
            Assert.That(details.ThreadPoolSize, Is.GreaterThan(0));
            Assert.That(details.Version, Does.StartWith("4."));
        }

        [Test]
        public async Task GetSchedulerDetails_TypeIsNotAvailable_ShouldNotThrow()
        {
            var clerk = new Quartz4SchedulerClerk(new ProxySchedulerStub(_scheduler));

            SchedulerDetails details = await clerk.GetSchedulerDetails();

            Assert.That(details.SchedulerRemote, Is.True);
            Assert.That(details.JobStoreType, Is.Null);
        }

        [Test]
        public async Task GetJobDetailsData_ShouldReturnDetails()
        {
            await _scheduler.AddJob(
                JobBuilder.Create<TestJob>()
                    .WithIdentity("job", "group")
                    .WithDescription("Description")
                    .StoreDurably()
                    .RequestRecovery()
                    .UsingJobData("key", "value")
                    .Build());

            JobDetailsData? data = await _clerk.GetJobDetailsData("job", "group");

            Assert.That(data!.JobDetails!.JobType, Is.EqualTo(typeof(TestJob)));
            Assert.That(data.JobDetails.Description, Is.EqualTo("Description"));
            Assert.That(data.JobDetails.Durable, Is.True);
            Assert.That(data.JobDetails.RequestsRecovery, Is.True);
            Assert.That(data.JobDetails.ConcurrentExecutionDisallowed, Is.False);
            Assert.That(data.JobDetails.PersistJobDataAfterExecution, Is.False);
            Assert.That(data.JobDataMap, Is.EqualTo(new Dictionary<string, object> { ["key"] = "value" }));
        }

        [Test]
        public async Task GetJobDetailsData_UnresolvableJobType_ShouldReturnOtherDetails()
        {
            await AddUnresolvableJob();

            JobDetailsData? data = await _clerk.GetJobDetailsData("unresolvable", "DEFAULT");

            Assert.That(data!.JobDetails!.JobType, Is.Null);
            Assert.That(data.JobDetails.Description, Is.EqualTo("Description"));
            Assert.That((await _clerk.GetSchedulerData()).JobsTotal, Is.EqualTo(1));
        }

        [Test]
        public async Task GetDetails_UnknownKeys_ShouldReturnNull()
        {
            Assert.That(await _clerk.GetJobDetailsData("unknown", "unknown"), Is.Null);
            Assert.That(await _clerk.GetTriggerDetailsData("unknown", "unknown"), Is.Null);
        }

        [Test]
        public async Task GetDetails_NullGroup_ShouldUseDefaultGroup()
        {
            await _scheduler.ScheduleJob(TestSchedulers.Job("job"), TestSchedulers.Trigger("trigger"));

            Assert.That(await _clerk.GetJobDetailsData("job", null!), Is.Not.Null);
            Assert.That(await _clerk.GetTriggerDetailsData("trigger", null!), Is.Not.Null);
        }

        [Test]
        public async Task GetTriggerDetailsData_ShouldReturnDetails()
        {
            await _scheduler.ScheduleJob(
                TestSchedulers.Job("job"),
                TriggerBuilder.Create()
                    .WithIdentity("trigger", "group")
                    .WithDescription("Description")
                    .WithPriority(7)
                    .UsingJobData("key", "value")
                    .WithCronSchedule(
                        "0 0 12 * * ?",
                        x => x.WithMisfireInstruction(CronTriggerMisfireInstruction.DoNothing))
                    .Build());

            TriggerDetailsData? data = await _clerk.GetTriggerDetailsData("trigger", "group");

            Assert.That(data!.PrimaryTriggerData.UniqueTriggerKey, Is.EqualTo("group.trigger"));
            Assert.That(data.PrimaryTriggerData.TriggerType, Is.InstanceOf<CronTriggerType>());
            Assert.That(data.SecondaryTriggerData.Description, Is.EqualTo("Description"));
            Assert.That(data.SecondaryTriggerData.Priority, Is.EqualTo(7));
            Assert.That(data.SecondaryTriggerData.MisfireInstruction, Is.EqualTo(2));
            Assert.That(data.JobDataMap, Is.EqualTo(new Dictionary<string, object> { ["key"] = "value" }));
        }

        private static void AssertHasJobs(SchedulerData data, int count)
        {
            Assert.That(data.JobsTotal, Is.EqualTo(count));
            Assert.That(data.JobGroups.Single().Jobs.Count, Is.EqualTo(count));
            Assert.That(
                data.JobGroups.Single().Jobs.Select(x => "trigger" + x.Name),
                Is.EqualTo(data.JobGroups.Single().Jobs.Select(x => x.Triggers.Single().Name)));
        }

        private async Task ScheduleJobs(int count)
        {
            await _scheduler.ScheduleJobs(Enumerable
                .Range(0, count)
                .ToDictionary(
                    x => TestSchedulers.Job(x.ToString()),
                    x => (IReadOnlyCollection<ITrigger>)new[] { TestSchedulers.Trigger("trigger" + x) }));
        }

        private async Task AddUnresolvableJob()
        {
            await _scheduler.AddJob(
                JobBuilder.Create()
                    .OfType(new JobType("Unknown.Job, UnknownAssembly"))
                    .WithIdentity("unresolvable")
                    .WithDescription("Description")
                    .StoreDurably()
                    .Build());
        }
    }
}