using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

namespace MidiHub.Midi;

/// <summary>
/// The FLOW 8's Bluetooth (BLE) control link: asks the mixer for a copy of its settings (it arrives on the USB
/// MIDI port and as Bluetooth notifications, see <see cref="Core.Flow8BluetoothDump"/>) and sends the few
/// control commands that are known.
/// Protocol details come from the flow-8-midi project's research; Behringer does not publish them.
/// </summary>
internal sealed class Flow8Bluetooth : IDisposable
{
    private static readonly Guid ServiceId = new("14839ad4-8d7e-415c-9a42-167340cf2339");
    private static readonly Guid CharacteristicId = new("0034594a-a8e7-4b1a-a6b1-cd5243059a57");

    // Packets end with a checksum: the sum of the other bytes, modulo 256.
    private static readonly byte[] SignIn =
        { 0x39, 0x01, 0xFD, 0x06, 0x2B, 0x06, 0x39, 0xF1, 0x7F, 0xE7, 0xB7, 0x27, 0x8B, 0x8F, 0x35, 0x5A, 0x49, 0x5C, 0x2A };
    private static readonly byte[] SessionStart = { 0x37, 0x01, 0x38 };
    private static readonly byte[] SendSettings = { 0x4B, 0x01, 0x4C };

    private BluetoothLEDevice? _device;
    private GattDeviceService? _service;
    private GattCharacteristic? _characteristic;
    private readonly object _queueLock = new();
    private readonly Dictionary<(byte, byte), byte> _pending = new();
    private Task _sender = Task.CompletedTask;

    public bool Connected => _characteristic != null && _device?.ConnectionStatus == BluetoothConnectionStatus.Connected;

    /// <summary>Bluetooth name of the connected mixer.</summary>
    public string? Name => _device?.Name;

    /// <summary>The link dropped (mixer switched off, out of range…). Raised on a background thread.</summary>
    public event Action? Lost;

    /// <summary>A notification from the mixer (raw packet). Raised on a background thread.</summary>
    public event Action<byte[]>? Notified;

    /// <summary>True if the mixer's notifications could be switched on (needed to read settings without USB).</summary>
    public bool Listening { get; private set; }

    /// <summary>Finds a FLOW 8 nearby, connects and signs in. Throws with a readable message if it can't.</summary>
    public async Task ConnectAsync(CancellationToken cancel)
    {
        Close();
        ulong address = await FindAsync(TimeSpan.FromSeconds(12), cancel);

        _device = await BluetoothLEDevice.FromBluetoothAddressAsync(address)
                  ?? throw new IOException("Windows could not open the FLOW 8's Bluetooth connection.");
        _device.ConnectionStatusChanged += (d, _) =>
        {
            if (d.ConnectionStatus == BluetoothConnectionStatus.Disconnected) Lost?.Invoke();
        };

        var services = await _device.GetGattServicesForUuidAsync(ServiceId, BluetoothCacheMode.Uncached);
        if (services.Status != GattCommunicationStatus.Success || services.Services.Count == 0)
            throw new IOException("Connected over Bluetooth, but the mixer's control service didn't answer. Switch the FLOW 8 off and on, then try again.");
        _service = services.Services[0];

        var characteristics = await _service.GetCharacteristicsForUuidAsync(CharacteristicId, BluetoothCacheMode.Uncached);
        if (characteristics.Status != GattCommunicationStatus.Success || characteristics.Characteristics.Count == 0)
            throw new IOException("The FLOW 8's Bluetooth control channel was not found.");
        _characteristic = characteristics.Characteristics[0];

        _characteristic.ValueChanged += (_, e) =>
        {
            var bytes = new byte[e.CharacteristicValue.Length];
            using (var reader = DataReader.FromBuffer(e.CharacteristicValue)) reader.ReadBytes(bytes);
            Notified?.Invoke(bytes);
        };
        try
        {
            var status = await _characteristic.WriteClientCharacteristicConfigurationDescriptorAsync(
                GattClientCharacteristicConfigurationDescriptorValue.Notify);
            Listening = status == GattCommunicationStatus.Success;
        }
        catch
        {
            // Some Windows Bluetooth drivers refuse this; settings then only arrive over USB.
            Listening = false;
        }

        await WriteAsync(SignIn);
        await Task.Delay(300, cancel);
        await WriteAsync(SessionStart);
        await Task.Delay(500, cancel);
    }

    /// <summary>Asks the mixer to send a copy of all its settings (to USB MIDI and as Bluetooth notifications).</summary>
    public Task RequestSettingsAsync() => WriteAsync(SendSettings);

    /// <summary>
    /// Sets a mixer parameter. Calls in quick succession (a fader being dragged) are merged: only the latest value
    /// per parameter is sent, one packet at a time.
    /// </summary>
    public void QueueParameter(byte strip, byte parameter, byte value)
    {
        lock (_queueLock)
        {
            _pending[(strip, parameter)] = value;
            if (_sender.IsCompleted) _sender = Task.Run(SendPendingAsync);
        }
    }

    private async Task SendPendingAsync()
    {
        while (true)
        {
            (byte Strip, byte Parameter) target;
            byte value;
            lock (_queueLock)
            {
                if (_pending.Count == 0) return;
                var first = _pending.First();
                target = first.Key;
                value = first.Value;
                _pending.Remove(first.Key);
            }
            try
            {
                await WriteAsync(Core.Flow8BluetoothDump.ParameterPacket(target.Strip, target.Parameter, value));
            }
            catch
            {
                lock (_queueLock) _pending.Clear();
                return;
            }
        }
    }

    private async Task WriteAsync(byte[] packet)
    {
        var characteristic = _characteristic ?? throw new IOException("Not connected to the FLOW 8 over Bluetooth.");
        using var writer = new DataWriter();
        writer.WriteBytes(packet);
        var result = await characteristic.WriteValueWithResultAsync(writer.DetachBuffer(), GattWriteOption.WriteWithResponse);
        if (result.Status != GattCommunicationStatus.Success)
            throw new IOException($"The FLOW 8 didn't accept a Bluetooth command ({result.Status}).");
    }

    /// <summary>Listens for Bluetooth advertisements until a FLOW 8 (by service or by name) shows up.</summary>
    private static async Task<ulong> FindAsync(TimeSpan timeout, CancellationToken cancel)
    {
        var found = new TaskCompletionSource<ulong>(TaskCreationOptions.RunContinuationsAsynchronously);
        var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
        watcher.Received += (_, e) =>
        {
            var ad = e.Advertisement;
            bool byService = ad.ServiceUuids.Contains(ServiceId);
            bool byName = ad.LocalName?.Contains("FLOW", StringComparison.OrdinalIgnoreCase) == true;
            if (byService || byName) found.TrySetResult(e.BluetoothAddress);
        };
        watcher.Stopped += (_, e) =>
        {
            if (e.Error != BluetoothError.Success)
                found.TrySetException(new IOException(e.Error == BluetoothError.RadioNotAvailable
                    ? "Bluetooth is off or this PC has no Bluetooth."
                    : $"Bluetooth search failed ({e.Error})."));
        };

        watcher.Start();
        try
        {
            var winner = await Task.WhenAny(found.Task, Task.Delay(timeout, cancel));
            if (winner != found.Task)
            {
                cancel.ThrowIfCancellationRequested();
                throw new IOException("No FLOW 8 found over Bluetooth. Is it switched on, close by, and not connected to the FLOW app on a phone?");
            }
            return await found.Task;
        }
        finally
        {
            watcher.Stop();
        }
    }

    public void Close()
    {
        Listening = false;
        _characteristic = null;
        _service?.Dispose();
        _service = null;
        _device?.Dispose();
        _device = null;
    }

    public void Dispose() => Close();
}
