namespace CrystalQuartz.Core.Quartz4.Tests
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using Quartz;

    public class TestJob : IJob
    {
        public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
        {
            return default;
        }
    }

    public class AnotherTestJob : TestJob
    {
    }

    public class FailingJob : IJob
    {
        public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("Job failed");
        }
    }

    public class ResultJob : IJob
    {
        public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
        {
            context.Result = "Job result";

            return default;
        }
    }

    /// <summary>
    /// Runs until the job execution is interrupted.
    /// </summary>
    public class LongRunningJob : IJob
    {
        public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }
}