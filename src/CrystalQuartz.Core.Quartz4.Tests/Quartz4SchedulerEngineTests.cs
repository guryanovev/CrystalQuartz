namespace CrystalQuartz.Core.Quartz4.Tests
{
    using System;
    using System.Collections.Concurrent;
    using System.Linq;
    using System.Threading.Tasks;
    using System.Threading.Tasks.Sources;
    using CrystalQuartz.Core.Contracts;
    using CrystalQuartz.Core.Domain.Events;
    using CrystalQuartz.Core.Quartz4.Tests.Stubs;
    using NUnit.Framework;
    using Quartz;

    [TestFixture]
    public class Quartz4SchedulerEngineTests
    {
        private IScheduler _scheduler = null!;
        private Quartz4SchedulerEngine _engine = null!;

        [SetUp]
        public async Task SetUp()
        {
            _scheduler = await TestSchedulers.CreateInMemory();
            _engine = new Quartz4SchedulerEngine();
        }

        [TearDown]
        public async Task TearDown()
        {
            await _scheduler.Shutdown();
        }

        [Test]
        public async Task CreateServices_ShouldAcceptAllKindsOfInstances()
        {
            object[] instances =
            {
                _scheduler,
                Task.FromResult(_scheduler),
                Task.FromResult<object>(_scheduler),
                new ValueTask<IScheduler>(_scheduler),
                new ValueTask<IScheduler>(Task.FromResult(_scheduler)),
            };

            foreach (object instance in instances)
            {
                SchedulerServices services = await _engine.CreateServices(instance, TestSchedulers.Options());

                Assert.That((await services.Clerk.GetSchedulerData()).Name, Is.EqualTo(_scheduler.SchedulerName));
                Assert.That(services.EventSource, Is.Not.Null);
            }
        }

        [Test]
        public async Task CreateServices_SameValueTaskTwice_ShouldAwaitItOnce()
        {
            object boxed = new ValueTask<IScheduler>(new SingleUseSource(_scheduler), 0);

            await _engine.CreateServices(boxed, TestSchedulers.Options());
            SchedulerServices services = await _engine.CreateServices(boxed, TestSchedulers.Options());

            Assert.That((await services.Clerk.GetSchedulerData()).Name, Is.EqualTo(_scheduler.SchedulerName));
        }

        [TestCase(null)]
        [TestCase("not a scheduler")]
        public void CreateServices_NotAScheduler_ShouldThrow(object? instance)
        {
            Assert.That(
                async () => await _engine.CreateServices(instance!, TestSchedulers.Options()),
                Throws.Exception.With.Message.EqualTo("An instance of Quartz 4 Scheduler expected"));
        }

        [Test]
        public async Task CreateServices_CalledTwice_ShouldNotDuplicateListeners()
        {
            await _engine.CreateServices(_scheduler, TestSchedulers.Options(true));
            await _engine.CreateServices(_scheduler, TestSchedulers.Options(true));

            Assert.That(_scheduler.ListenerManager.GetTriggerListeners().Count, Is.EqualTo(1));
            Assert.That(_scheduler.ListenerManager.GetJobListeners().Count, Is.EqualTo(1));
        }

        [Test]
        public async Task CreateServices_Proxy_ShouldNotCreateEventSource()
        {
            SchedulerServices services = await _engine.CreateServices(
                new ProxySchedulerStub(_scheduler),
                TestSchedulers.Options(true));

            Assert.That(services.EventSource, Is.Null);
        }

        [Test]
        public void CreateStandardRemoteScheduler_ShouldFail()
        {
            Assert.That(
                async () => await _engine.CreateStandardRemoteScheduler("tcp://localhost:555"),
                Throws.InstanceOf<NotSupportedException>().With.Message.Contains("tcp://localhost:555"));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task EventSource_JobSucceeded_ShouldEmitEvents(bool extractErrors)
        {
            RawSchedulerEvent[] events = await GetEventsOf<ResultJob>(extractErrors);

            Assert.That(events.Select(x => x.EventType), Is.EqualTo(new[] { SchedulerEventType.Fired, SchedulerEventType.Complete }));
            Assert.That(events.Select(x => x.ItemKey), Is.All.EqualTo("triggers.trigger"));
            Assert.That(events[0].FireInstanceId, Is.Not.Empty);
            Assert.That(events[1].FireInstanceId, Is.EqualTo(events[0].FireInstanceId));
            Assert.That(events[1].RawJobResult, Is.EqualTo("Job result"));
            Assert.That(events[1].Error, Is.Null);
        }

        [Test]
        public async Task EventSource_JobFailed_ShouldExtractOriginalError()
        {
            RawSchedulerEvent[] events = await GetEventsOf<FailingJob>(true);

            Assert.That(events[1].Error, Is.InstanceOf<InvalidOperationException>());
            Assert.That(events[1].Error!.Message, Is.EqualTo("Job failed"));
        }

        [Test]
        public async Task EventSource_JobFailedAndErrorsAreNotExtracted_ShouldCompleteWithoutError()
        {
            RawSchedulerEvent[] events = await GetEventsOf<FailingJob>(false);

            Assert.That(events[1].EventType, Is.EqualTo(SchedulerEventType.Complete));
            Assert.That(events[1].Error, Is.Null);
        }

        private async Task<RawSchedulerEvent[]> GetEventsOf<TJob>(bool extractErrors)
            where TJob : IJob
        {
            var events = new ConcurrentQueue<RawSchedulerEvent>();
            SchedulerServices services = await _engine.CreateServices(_scheduler, TestSchedulers.Options(extractErrors));
            services.EventSource!.EventEmitted += (sender, args) => events.Enqueue(args.Payload);

            await _scheduler.Start();
            await _scheduler.ScheduleJob(
                JobBuilder.Create().OfType(new JobType(typeof(TJob))).Build(),
                TriggerBuilder.Create().WithIdentity("trigger", "triggers").StartNow().Build());

            await TestSchedulers.WaitFor(() => Task.FromResult(events.Count >= 2));
            await _scheduler.Shutdown(true);

            Assert.That(events.Count, Is.EqualTo(2));

            return events.ToArray();
        }

        private class SingleUseSource : IValueTaskSource<IScheduler>
        {
            private readonly IScheduler _scheduler;
            private bool _used;

            public SingleUseSource(IScheduler scheduler)
            {
                _scheduler = scheduler;
            }

            public IScheduler GetResult(short token)
            {
                if (_used)
                {
                    throw new InvalidOperationException("ValueTask has been awaited twice");
                }

                _used = true;

                return _scheduler;
            }

            public ValueTaskSourceStatus GetStatus(short token) => ValueTaskSourceStatus.Succeeded;

            public void OnCompleted(Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags) =>
                continuation(state);
        }
    }
}