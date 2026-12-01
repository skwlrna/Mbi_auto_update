namespace FishingAutomation;

internal enum ProductionPriority { Crafting, Altering }

internal sealed record ProductionPriorityPeriod(TimeOnly Start, ProductionPriority Work);

internal sealed record ProductionTimePriority(bool Enabled, ProductionPriorityPeriod[] Periods)
{
    internal static ProductionTimePriority Default => new(false,
        [new(new TimeOnly(1, 0), ProductionPriority.Crafting),
         new(new TimeOnly(7, 0), ProductionPriority.Altering)]);

    internal void Validate()
    {
        if (Periods is null || Periods.Length == 0 ||
            Periods.Any(period => period is null || !Enum.IsDefined(period.Work)) ||
            Periods.Select(period => period.Start).Distinct().Count() != Periods.Length)
            throw new InvalidDataException("시간대를 한 개 이상 입력하고 시작 시간이 겹치지 않게 설정하세요.");
    }

    internal ProductionPriority ForTime(TimeOnly time)
    {
        var ordered = Periods.OrderBy(period => period.Start).ToArray();
        return (ordered.LastOrDefault(period => period.Start <= time) ?? ordered[^1]).Work;
    }

    internal ProductionPriority Current =>
        ForTime(TimeOnly.FromDateTime(DateTime.UtcNow.AddHours(9)));
}
