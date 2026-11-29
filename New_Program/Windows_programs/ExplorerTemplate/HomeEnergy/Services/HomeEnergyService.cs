using ExplorerTemplate.HomeEnergy.Contracts;
using ExplorerTemplate.HomeEnergy.Models;

namespace ExplorerTemplate.HomeEnergy.Services;

public sealed class HomeEnergyService(IHomeTelemetryTransport transport, IHomeEnergyStore store)
{
    private readonly Dictionary<string, DeviceConnectionState> _states = [];

    public IReadOnlyCollection<DeviceConnectionState> ConnectionStates => _states.Values;

    public async Task PollOnceAsync(CancellationToken cancellationToken = default)
    {
        var settings = await store.LoadSettingsAsync(cancellationToken);
        foreach (var device in settings.Devices.Where(x => x.IsEnabled))
        {
            try
            {
                var samples = await transport.ReadAsync(device, cancellationToken);
                await store.AppendSamplesAsync(samples, cancellationToken);
                _states[device.DeviceId] = new DeviceConnectionState(device.DeviceId, true,
                    DateTime.UtcNow, $"Получено измерений: {samples.Count}");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                var previous = _states.TryGetValue(device.DeviceId, out var state) ? state.LastSuccessUtc : null;
                _states[device.DeviceId] = new DeviceConnectionState(device.DeviceId, false, previous, ex.Message);
            }
        }
    }
}
