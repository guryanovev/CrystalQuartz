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
    using NUnit.Framework;
    using Quartz;

    [TestFixture(false)]
    [TestFixture(true)]
    public class Quartz4SchedulerCommanderTests
    {
        private static readonly TriggerType Hourly = new SimpleTriggerType(-1, 3600000, 0);

        private readonly bool _persistent;

        private string _databasePath = string.Empty;
        private IScheduler _scheduler = null!;
        private Quartz4SchedulerClerk _clerk = null!;
        private Quartz4SchedulerCommander _commander = null!;

        public Quartz4SchedulerCommanderTests(bool persistent)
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
            _commander = new Quartz4SchedulerCommander(_scheduler);
        }

        [TearDown]
        public async Task TearDown()
        {
            await _scheduler.Shutdown(true);
            File.Delete(_databasePath);
        }

        [Test]
        public async Task ScheduleJob_ExistingJob_ShouldAddTrigger()
        {
            await ScheduleJob("job", "group", "trigger");

            await _commander.ScheduleJob(
                "job",
                "group",
                "new",
                new CronTriggerType("0 0 12 * * ?"),
                new Dictionary<string, object> { ["key"] = 42 });

            TriggerDetailsData? trigger = await _clerk.GetTriggerDetailsData("new", "DEFAULT");
            Assert.That(trigger!.PrimaryTriggerData.TriggerType, Is.InstanceOf<CronTriggerType>());
            Assert.That(trigger.JobDataMap["key"], Is.EqualTo(42));
        }

        [TestCase(null)]
        [TestCase("")]
        public async Task ScheduleJob_ExistingJobAndNoTriggerName_ShouldGenerateName(string? triggerName)
        {
            await ScheduleJob("job", "DEFAULT", "trigger");

            await _commander.ScheduleJob("job", null!, triggerName, Hourly, null);

            JobData job = (await _clerk.GetSchedulerData()).JobGroups.Single().Jobs.Single();
            Assert.That(job.Triggers.Count, Is.EqualTo(2));
            Assert.That(job.Triggers.Select(x => x.Name), Has.None.Empty);
        }

        [TestCase("job", "group", "job", "group")]
        [TestCase("job", null, "job", "DEFAULT")]
        [TestCase("job", "", "job", "DEFAULT")]
        [TestCase(null, "group", null, "group")]
        [TestCase("", "group", null, "group")]
        [TestCase(null, null, null, "DEFAULT")]
        [TestCase("", "", null, "DEFAULT")]
        public async Task ScheduleJob_NewJob_ShouldCreateJob(string? name, string? group, string? expectedName, string expectedGroup)
        {
            await _commander.ScheduleJob(
                name,
                group,
                typeof(TestJob),
                null,
                new SimpleTriggerType(5, 1000, 0),
                new Dictionary<string, object> { ["key"] = "value" });

            JobGroupData jobGroup = (await _clerk.GetSchedulerData()).JobGroups.Single();
            JobData job = jobGroup.Jobs.Single();
            Assert.That(jobGroup.Name, Is.EqualTo(expectedGroup));
            Assert.That(job.Name, expectedName == null ? Is.Not.Empty : Is.EqualTo(expectedName));

            var triggerType = (SimpleTriggerType)job.Triggers.Single().TriggerType;
            Assert.That(triggerType.RepeatCount, Is.EqualTo(5));
            Assert.That(triggerType.RepeatInterval, Is.EqualTo(1000));

            JobDetailsData? details = await _clerk.GetJobDetailsData(job.Name, jobGroup.Name);
            Assert.That(details!.JobDetails!.JobType, Is.EqualTo(typeof(TestJob)));
            Assert.That(details.JobDataMap!["key"], Is.EqualTo("value"));
        }

        [Test]
        public async Task ScheduleJob_TriggerAlreadyExists_ShouldThrow()
        {
            await ScheduleJob("job", "group", "trigger");

            Assert.That(
                async () => await _commander.ScheduleJob("job", "group", "trigger", Hourly, null),
                Throws.InstanceOf<ObjectAlreadyExistsException>());
        }

        [Test]
        public async Task Delete_ShouldRemoveItems()
        {
            await ScheduleJob("job1", "group1", "trigger1");
            await ScheduleJob("job2", "group1", "trigger2");
            await ScheduleJob("job3", "group2", "trigger3");
            await ScheduleJob("job4", "group2", "trigger4");
            await ScheduleJob("job5", "group2", "trigger5");

            await _commander.DeleteJobGroup("group1");
            await _commander.DeleteJob("job3", "group2");
            await _commander.DeleteTrigger("trigger4", "DEFAULT");

            JobGroupData group = (await _clerk.GetSchedulerData()).JobGroups.Single();
            Assert.That(group.Name, Is.EqualTo("group2"));
            Assert.That(group.Jobs.Single().Name, Is.EqualTo("job5"));
        }

        [Test]
        public async Task PauseAndResume_ShouldAffectRequestedItemsOnly()
        {
            await ScheduleJob("job1", "group1", "trigger1");
            await ScheduleJob("job2", "group1", "trigger2");
            await ScheduleJob("job3", "group2", "trigger3");

            await _commander.PauseJobGroup("group1");
            Assert.That(await GetPausedTriggers(), Is.EqualTo("trigger1,trigger2"));

            await _commander.ResumeJob("job1", "group1");
            Assert.That(await GetPausedTriggers(), Is.EqualTo("trigger2"));

            await _commander.ResumeJobGroup("group1");
            Assert.That(await GetPausedTriggers(), Is.Empty);

            await _commander.PauseJob("job2", "group1");
            Assert.That(await GetPausedTriggers(), Is.EqualTo("trigger2"));

            await _commander.PauseTrigger("trigger3", "DEFAULT");
            Assert.That(await GetPausedTriggers(), Is.EqualTo("trigger2,trigger3"));

            await _commander.ResumeTrigger("trigger3", "DEFAULT");
            Assert.That(await GetPausedTriggers(), Is.EqualTo("trigger2"));

            await _commander.PauseAllJobs();
            Assert.That(await GetPausedTriggers(), Is.EqualTo("trigger1,trigger2,trigger3"));

            await _commander.ResumeAllJobs();
            Assert.That(await GetPausedTriggers(), Is.Empty);
        }

        [Test]
        public async Task ExecuteNow_ShouldRunJob()
        {
            await ScheduleJob("job", "group", "trigger");
            await _commander.StartScheduler();

            await _commander.ExecuteNow("job", "group");

            await TestSchedulers.WaitFor(async () => (await _clerk.GetSchedulerData()).JobsExecuted == 1);
        }

        [Test]
        public async Task SchedulerCommands_ShouldChangeStatus()
        {
            await _commander.StartScheduler();
            Assert.That(_scheduler.Status, Is.EqualTo(Quartz.SchedulerStatus.Running));

            await _commander.StandbyScheduler();
            Assert.That(_scheduler.Status, Is.EqualTo(Quartz.SchedulerStatus.Standby));

            await _commander.StopScheduler();
            Assert.That(_scheduler.Status, Is.EqualTo(Quartz.SchedulerStatus.Shutdown));
        }

        private async Task ScheduleJob(string job, string group, string trigger)
        {
            await _scheduler.ScheduleJob(TestSchedulers.Job(job, group), TestSchedulers.Trigger(trigger));
        }

        private async Task<string> GetPausedTriggers()
        {
            return string.Join(",", (await _clerk.GetSchedulerData())
                .JobGroups
                .SelectMany(x => x.Jobs)
                .SelectMany(x => x.Triggers)
                .Where(x => x.Status == ActivityStatus.Paused)
                .Select(x => x.Name)
                .OrderBy(x => x, StringComparer.Ordinal));
        }
    }
}