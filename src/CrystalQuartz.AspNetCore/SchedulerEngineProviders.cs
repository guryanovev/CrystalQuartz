namespace CrystalQuartz.AspNetCore
{
    using System;
    using System.Collections.Generic;
    using CrystalQuartz.Core.Contracts;
    using CrystalQuartz.Core.Quartz2;
    using CrystalQuartz.Core.Quartz3;
#if NET10_0_OR_GREATER
    using CrystalQuartz.Core.Quartz4;
#endif

    public static class SchedulerEngineProviders
    {
        public static readonly IDictionary<int, Func<ISchedulerEngine>> SchedulerEngineResolvers = new Dictionary<int, Func<ISchedulerEngine>>
        {
            { 2, () => new Quartz2SchedulerEngine() },
            { 3, () => new Quartz3SchedulerEngine() },
#if NET10_0_OR_GREATER
            { 4, () => new Quartz4SchedulerEngine() },
#endif
        };
    }
}