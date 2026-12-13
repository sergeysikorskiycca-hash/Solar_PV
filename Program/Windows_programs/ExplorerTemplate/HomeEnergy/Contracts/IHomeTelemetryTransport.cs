using ExplorerTemplate.HomeEnergy.Models;

namespace ExplorerTemplate.HomeEnergy.Contracts;

public interface IHomeTelemetryTransport
{
    Task<IReadOnlyList<TelemetrySample>> ReadAsync(HomeEnergyDevice device, CancellationToken cancellationToken);
    Task<bool> TestConnectionAsync(HomeEnergyDevice device, CancellationToken cancellationToken);
}

public interface IHomeEnergyStore
{
    Task<HomeEnergySettings> LoadSettingsAsync(CancellationToken cancellationToken = default);
    Task SaveSettingsAsync(HomeEnergySettings settings, CancellationToken cancellationToken = default);
    Task AppendSamplesAsync(IEnumerable<TelemetrySample> samples, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TelemetrySample>> ReadSamplesAsync(DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);
}
