using ExplorerTemplate.HomeEnergy.Models;

namespace ExplorerTemplate.HomeEnergy.Services;

public static class EnergyCalculator
{
    public static double? FromCumulativeCounter(double previousWh, double currentWh)
    {
        if (!double.IsFinite(previousWh) || !double.IsFinite(currentWh) ||
            previousWh < 0 || currentWh < previousWh) return null;
        return currentWh - previousWh;
    }

    public static double? IntegratePowerWh(double previousWatts, DateTime previousUtc,
        double currentWatts, DateTime currentUtc, TimeSpan maximumGap)
    {
        if (!double.IsFinite(previousWatts) || !double.IsFinite(currentWatts) ||
            previousWatts < 0 || currentWatts < 0) return null;
        var elapsed = currentUtc - previousUtc;
        if (elapsed <= TimeSpan.Zero || elapsed > maximumGap) return null;
        return ((previousWatts + currentWatts) / 2d) * elapsed.TotalHours;
    }

    public static VoltageExtremes GetVoltageExtremes(IEnumerable<TelemetrySample> samples)
    {
        var values = samples.Where(x => x.MetricId.Equals("voltage", StringComparison.OrdinalIgnoreCase) &&
                                        (x.Quality is MeasurementQuality.Valid or MeasurementQuality.Estimated) &&
                                        x.Origin == MeasurementOrigin.Real).ToArray();
        if (values.Length == 0) return new VoltageExtremes(null, null, null, null);
        var min = values.MinBy(x => x.Value)!;
        var max = values.MaxBy(x => x.Value)!;
        return new VoltageExtremes(min.Value, min.TimestampUtc, max.Value, max.TimestampUtc, min.Unit);
    }
}
