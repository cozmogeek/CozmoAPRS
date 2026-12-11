using CozmoAPRS.Models.Settings;
using CozmoAPRS.Services.Tnc;
using CozmoAPRS.ViewModels;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Bluetooth.Rfcomm;
using Xunit;

namespace CozmoAPRS.Tests;

public class BluetoothKissTncTests
{
    [Fact]
    public void OpeningBluetoothMode_SeedsSavedDevice_WithoutScanning()
    {
        var settings = TestSettings.Create();
        settings.Current.Tnc.Mode = TncMode.BluetoothKiss;
        settings.Current.Tnc.BluetoothAddress = "50:F8:AD:6B:14:44";
        settings.Current.Tnc.BluetoothDeviceName = "walkie-talkie";
        settings.Current.Tnc.BluetoothLink = BluetoothLinkKind.BleGatt;

        var catalog = new FakeBluetoothCatalog(
        [
            new BluetoothDeviceInfo
            {
                Address = "11:22:33:44:55:66",
                Name = "ShouldNotAppearUntilRefresh",
                IsPaired = true
            }
        ]);

        var vm = new TncConfigViewModel(settings, catalog);

        Assert.Equal(0, catalog.ListDevicesAsyncCallCount);
        Assert.False(vm.IsBluetoothScanning);
        Assert.Single(vm.BluetoothDevices);
        Assert.Equal("50:F8:AD:6B:14:44", vm.SelectedBluetoothDevice?.Address);
        Assert.Equal(BluetoothLinkKind.BleGatt, vm.BluetoothLink);
        Assert.Contains("Saved", vm.BluetoothStatus, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SwitchingToBluetoothMode_DoesNotAutoRefresh()
    {
        var settings = TestSettings.Create();
        var catalog = new FakeBluetoothCatalog([]);
        var vm = new TncConfigViewModel(settings, catalog);
        Assert.Equal(TncMode.NetworkKiss, vm.Mode);

        vm.Mode = TncMode.BluetoothKiss;

        Assert.Equal(0, catalog.ListDevicesAsyncCallCount);
        Assert.False(vm.IsBluetoothScanning);
    }

    [Fact]
    public async Task TryApply_BluetoothMode_RequiresAddress()
    {
        var settings = TestSettings.Create();
        var catalog = new FakeBluetoothCatalog([]);
        var vm = new TncConfigViewModel(settings, catalog)
        {
            Mode = TncMode.BluetoothKiss,
            BluetoothAddress = string.Empty
        };
        await WaitForScanIdleAsync(vm);

        Assert.False(vm.TryApply(out var error));
        Assert.Contains("Bluetooth", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TryApply_BluetoothMode_PersistsBleDevice()
    {
        var settings = TestSettings.Create();
        settings.Current.Tnc.ComPort = string.Empty;
        var catalog = new FakeBluetoothCatalog([]);
        var vm = new TncConfigViewModel(settings, catalog)
        {
            Mode = TncMode.BluetoothKiss,
            BluetoothAddress = "50:f8:ad:6b:14:44",
            BluetoothDeviceName = "walkie-talkie",
            BluetoothLink = BluetoothLinkKind.BleGatt,
            ComPort = string.Empty
        };
        await WaitForScanIdleAsync(vm);

        Assert.True(vm.TryApply(out var error), error);
        Assert.Equal(TncMode.BluetoothKiss, settings.Current.Tnc.Mode);
        Assert.Equal("50:F8:AD:6B:14:44", settings.Current.Tnc.BluetoothAddress);
        Assert.Equal("walkie-talkie", settings.Current.Tnc.BluetoothDeviceName);
        Assert.Equal(BluetoothLinkKind.BleGatt, settings.Current.Tnc.BluetoothLink);
    }

    [Fact]
    public void TncDebugLogging_DefaultsOff_AndPersistsWhenEnabled()
    {
        Assert.False(new TncSettings().DebugLogging);

        var settings = TestSettings.Create();
        Assert.False(settings.Current.Tnc.DebugLogging);

        var vm = new TncConfigViewModel(settings, new FakeBluetoothCatalog([]));
        Assert.False(vm.DebugLogging);

        vm.DebugLogging = true;
        Assert.True(vm.TryApply(out var error), error);
        Assert.True(settings.Current.Tnc.DebugLogging);

        var reloaded = new TncConfigViewModel(settings, new FakeBluetoothCatalog([]));
        Assert.True(reloaded.DebugLogging);
    }

    [Fact]
    public void TryApply_SerialMode_StillRequiresComPort_NotBluetoothAddress()
    {
        var settings = TestSettings.Create();
        var vm = new TncConfigViewModel(settings, new FakeBluetoothCatalog([]))
        {
            Mode = TncMode.SerialKiss,
            ComPort = string.Empty,
            BluetoothAddress = "AA:BB:CC:DD:EE:FF"
        };

        Assert.False(vm.TryApply(out var error));
        Assert.Contains("COM", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RefreshBluetoothDevices_SelectsSavedAddress_AsyncOffUiPath()
    {
        var settings = TestSettings.Create();
        settings.Current.Tnc.Mode = TncMode.BluetoothKiss;
        settings.Current.Tnc.BluetoothAddress = "11:22:33:44:55:66";
        settings.Current.Tnc.BluetoothDeviceName = "Mobilinkd TNC4";

        var catalog = new FakeBluetoothCatalog(
        [
            new BluetoothDeviceInfo
            {
                Address = "11:22:33:44:55:66",
                Name = "Mobilinkd TNC4",
                IsPaired = true
            },
            new BluetoothDeviceInfo
            {
                Address = "AA:BB:CC:DD:EE:FF",
                Name = "Other",
                IsPaired = true
            }
        ]);

        var vm = new TncConfigViewModel(settings, catalog);
        Assert.Equal(TncMode.BluetoothKiss, vm.Mode);
        Assert.Single(vm.BluetoothDevices); // seeded saved device only

        var progressSignals = new List<bool>();
        vm.BluetoothScanProgressChanged += (_, scanning) => progressSignals.Add(scanning);

        await vm.RefreshBluetoothDevicesCommand.ExecuteAsync(null);

        Assert.False(vm.IsBluetoothScanning);
        Assert.Equal([true, false], progressSignals);
        Assert.NotNull(vm.SelectedBluetoothDevice);
        Assert.Equal("11:22:33:44:55:66", vm.SelectedBluetoothDevice!.Address);
        Assert.Equal(2, vm.BluetoothDevices.Count);
        Assert.True(catalog.ListDevicesAsyncCallCount >= 1);
    }

    [Fact]
    public void TryApply_BlocksWhileScanning()
    {
        var settings = TestSettings.Create();
        var vm = new TncConfigViewModel(settings, new FakeBluetoothCatalog([]))
        {
            Mode = TncMode.BluetoothKiss,
            BluetoothAddress = "AA:BB:CC:DD:EE:FF",
            IsBluetoothScanning = true
        };

        Assert.False(vm.TryApply(out var error));
        Assert.Contains("search", error, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("9C139E9D8D55", "9C:13:9E:9D:8D:55")]
    [InlineData("9c:13:9e:9d:8d:55", "9C:13:9E:9D:8D:55")]
    [InlineData("9C-13-9E-9D-8D-55", "9C:13:9E:9D:8D:55")]
    public void NormalizeAddress_AcceptsWindowsAndColonForms(string raw, string expected)
    {
        Assert.Equal(expected, BluetoothDeviceCatalog.NormalizeAddress(raw));
    }

    [Fact]
    public void BleDevice_DisplayLabel_MarksBleAndIsSelectable()
    {
        var ble = new BluetoothDeviceInfo
        {
            Address = "50:F8:AD:6B:14:44",
            Name = "walkie-talkie",
            IsPaired = true,
            Link = BluetoothLinkKind.BleGatt
        };

        Assert.True(ble.IsBle);
        Assert.Contains(BluetoothDeviceInfo.BleLabelSuffix, ble.DisplayLabel, StringComparison.Ordinal);
        Assert.DoesNotContain("not supported", ble.DisplayLabel, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SelectingBleDevice_PersistsBleLink()
    {
        var settings = TestSettings.Create();
        var classic = new BluetoothDeviceInfo
        {
            Address = "11:22:33:44:55:66",
            Name = "Mobilinkd",
            IsPaired = true,
            Link = BluetoothLinkKind.ClassicSpp
        };
        var ble = new BluetoothDeviceInfo
        {
            Address = "50:F8:AD:6B:14:44",
            Name = "Radtel 950",
            IsPaired = true,
            Link = BluetoothLinkKind.BleGatt
        };
        var catalog = new FakeBluetoothCatalog([classic, ble]);
        var vm = new TncConfigViewModel(settings, catalog)
        {
            Mode = TncMode.BluetoothKiss
        };
        await WaitForScanIdleAsync(vm);
        await vm.RefreshBluetoothDevicesCommand.ExecuteAsync(null);

        vm.SelectedBluetoothDevice = ble;

        Assert.Equal(ble.Address, vm.SelectedBluetoothDevice?.Address);
        Assert.Equal(ble.Address, vm.BluetoothAddress);
        Assert.Equal(BluetoothLinkKind.BleGatt, vm.BluetoothLink);
        Assert.True(vm.TryApply(out var error), error);
        Assert.Equal(BluetoothLinkKind.BleGatt, settings.Current.Tnc.BluetoothLink);
    }

    [Fact]
    public void BluetoothKissTransport_EndpointDescription_UsesNameAndAddress()
    {
        var transport = new BluetoothKissTransport(new TncSettings
        {
            Mode = TncMode.BluetoothKiss,
            BluetoothAddress = "11:22:33:44:55:66",
            BluetoothDeviceName = "Mobilinkd"
        });

        Assert.Equal("bt:Mobilinkd (11:22:33:44:55:66)", transport.EndpointDescription);
        Assert.False(transport.IsOpen);
    }

    [Fact]
    public void BluetoothBleKissTransport_EndpointDescription_UsesBlePrefix()
    {
        var transport = new BluetoothBleKissTransport(new TncSettings
        {
            Mode = TncMode.BluetoothKiss,
            BluetoothLink = BluetoothLinkKind.BleGatt,
            BluetoothAddress = "50:F8:AD:6B:14:44",
            BluetoothDeviceName = "walkie-talkie"
        });

        Assert.Equal("ble:walkie-talkie (50:F8:AD:6B:14:44)", transport.EndpointDescription);
        Assert.False(transport.IsOpen);
    }

    [Fact]
    public void BluetoothBleKissTransport_ParseAddress()
    {
        Assert.True(BluetoothBleKissTransport.TryParseAddress("50:F8:AD:6B:14:44", out var addr));
        Assert.Equal(0x50F8AD6B1444UL, addr);
    }

    [Theory]
    [InlineData(5, 1, 5)]
    [InlineData(5, 2, 5)]
    [InlineData(5, 10, 5)]
    [InlineData(0, 3, 0)]
    [InlineData(20, 1, 20)]
    [InlineData(20, 5, 20)]
    public void BleReconnectPolicy_UsesConfiguredDelay_NoExponentialBackoff(
        int configured,
        int failures,
        int expected)
    {
        Assert.Equal(expected, BleReconnectPolicy.ComputeDelaySeconds(configured, failures));
    }

    [Fact]
    public void BleWrite_PrefersWriteWithResponse_WhenWritePropertySet()
    {
        // Mirrors Radtel FF31 / BLE-KISS: do not prefer write-without-response when Write is available.
        const GattCharacteristicProperties both =
            GattCharacteristicProperties.Write | GattCharacteristicProperties.WriteWithoutResponse;
        Assert.True(BluetoothBleKissTransport.PreferWriteWithResponse(both));
        Assert.True(BluetoothBleKissTransport.PreferWriteWithResponse(GattCharacteristicProperties.Write));
        Assert.False(
            BluetoothBleKissTransport.PreferWriteWithResponse(GattCharacteristicProperties.WriteWithoutResponse));
    }

    [Fact]
    public void BleWrite_FerriteFfe1_PrefersWriteWithoutResponse()
    {
        const GattCharacteristicProperties both =
            GattCharacteristicProperties.Write | GattCharacteristicProperties.WriteWithoutResponse;
        // FFE1 fallback (UART dump) uses WNR; FF31 KISS uses WR; Benshi prefers WR.
        Assert.False(BluetoothBleKissTransport.PreferWriteMode("FFE1", both));
        Assert.True(BluetoothBleKissTransport.PreferWriteMode("FF31", both));
        Assert.True(BluetoothBleKissTransport.PreferWriteMode("BENSHI-TX", both));
    }

    [Theory]
    [InlineData("UV-PRO", true)]
    [InlineData("UV‐PRO", true)] // unicode hyphen U+2010
    [InlineData("UV_PRO", true)]
    [InlineData("uv pro", true)]
    [InlineData("BTECH UV-50 Pro", true)]
    [InlineData("UV50PRO", true)]
    [InlineData("VR-N76", true)]
    [InlineData("GA-5WB", true)]
    [InlineData("walkie-talkie", false)]
    [InlineData("RT-950 Pro", false)]
    public void Benshi_DetectsUvProFamilyNames(string name, bool expected) =>
        Assert.Equal(expected, Protocol.BenshiCodec.LooksLikeBenshiName(name));

    [Fact]
    public void SelectingUvProDevice_ForcesBleGatt()
    {
        var settings = TestSettings.Create();
        var catalog = new FakeBluetoothCatalog(
        [
            new BluetoothDeviceInfo
            {
                Address = "AA:BB:CC:DD:EE:FF",
                Name = "UV-PRO",
                IsPaired = true,
                Link = BluetoothLinkKind.ClassicSpp
            }
        ]);
        var vm = new TncConfigViewModel(settings, catalog)
        {
            Mode = TncMode.BluetoothKiss
        };
        vm.SelectedBluetoothDevice = catalog.ListDevices()[0];
        Assert.Equal(BluetoothLinkKind.BleGatt, vm.BluetoothLink);
    }

    [Fact]
    public async Task TryApply_UvProWithAuto_CoercesToBleGatt()
    {
        var settings = TestSettings.Create();
        settings.Current.Tnc.ComPort = string.Empty;
        var catalog = new FakeBluetoothCatalog([]);
        var vm = new TncConfigViewModel(settings, catalog)
        {
            Mode = TncMode.BluetoothKiss,
            BluetoothAddress = "AA:BB:CC:DD:EE:FF",
            BluetoothDeviceName = "UV-PRO",
            BluetoothLink = BluetoothLinkKind.Auto
        };
        await WaitForScanIdleAsync(vm);

        Assert.True(vm.TryApply(out var error), error);
        Assert.Equal(BluetoothLinkKind.BleGatt, settings.Current.Tnc.BluetoothLink);
        Assert.Equal(BluetoothLinkKind.BleGatt, vm.BluetoothLink);
    }

    [Fact]
    public void LoadSettings_UvProAuto_CoercesToBleGatt()
    {
        var settings = TestSettings.Create();
        settings.Current.Tnc.Mode = TncMode.BluetoothKiss;
        settings.Current.Tnc.BluetoothAddress = "AA:BB:CC:DD:EE:FF";
        settings.Current.Tnc.BluetoothDeviceName = "UV-PRO";
        settings.Current.Tnc.BluetoothLink = BluetoothLinkKind.Auto;

        var vm = new TncConfigViewModel(settings, new FakeBluetoothCatalog([]));
        Assert.Equal(BluetoothLinkKind.BleGatt, vm.BluetoothLink);
    }

    [Fact]
    public void UnwrapKissDataPayload_ReturnsAx25FromTxDelayBundle()
    {
        var ax25 = new byte[] { 0xAA, 0xBB, 0xCC, 0xDD };
        var kiss = Protocol.KissFraming.EncodeWithTxDelay(ax25, txDelayUnits: 30);
        var unwrapped = BluetoothBleKissTransport.UnwrapKissDataPayload(kiss);
        Assert.Equal(ax25, unwrapped);
        Assert.Null(BluetoothBleKissTransport.UnwrapKissDataPayload([0x01, 0x02]));
    }

    [Fact]
    public void BluetoothLinkKind_IncludesAuto_AndSppProbeIsFast()
    {
        Assert.Contains(BluetoothLinkKind.Auto, Enum.GetValues<BluetoothLinkKind>());
        Assert.True(BluetoothBleKissTransport.LooksLikeFerriteUartBridge("walkie-talkie"));
        Assert.True(BluetoothKissTransport.ClassicSppProbeTimeoutMs <= 3000);
        Assert.True(BluetoothKissTransport.ClassicSppProbeTimeoutMs >= 500);
    }

    [Fact]
    public void BleWrite_Radtel_CapsChunkAndPaces()
    {
        Assert.Equal(20, BluetoothBleKissTransport.CapChunkForProfile("Radtel-FFE0", 182));
        Assert.Equal(182, BluetoothBleKissTransport.CapChunkForProfile("BLE-KISS", 182));
        Assert.Equal(50, BluetoothBleKissTransport.InterChunkDelayMs("Radtel-FFE0", writeWithResponse: true));
        Assert.Equal(0, BluetoothBleKissTransport.InterChunkDelayMs("BLE-KISS", writeWithResponse: true));
    }

    [Theory]
    [InlineData("walkie-talkie", true)]
    [InlineData("Ferrite RT-950", true)]
    [InlineData("RT-950 Pro", false)]
    [InlineData("", false)]
    public void BleWrite_DetectsFerriteUartBridgeName(string name, bool expected) =>
        Assert.Equal(expected, BluetoothBleKissTransport.LooksLikeFerriteUartBridge(name));

    [Fact]
    public void BluetoothKissTransport_Open_RequiresAddress()
    {
        var transport = new BluetoothKissTransport(new TncSettings
        {
            Mode = TncMode.BluetoothKiss,
            BluetoothAddress = string.Empty
        });

        var ex = Assert.ThrowsAny<Exception>(() => transport.OpenAsync().GetAwaiter().GetResult());
        Assert.Contains("address", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BluetoothKissTransport_ParseAddress_And_EmptyRfcommDoesNotIndexOor()
    {
        Assert.True(BluetoothKissTransport.TryParseAddress("50:F8:AD:6B:14:44", out var addr));
        Assert.Equal(0x50F8AD6B1444UL, addr);
        // Regression: InTheHand Windows ConnectAsync did Services[0] on empty list → index OOR.
        Assert.Null(BluetoothKissTransport.PickRfcommService(Array.Empty<RfcommDeviceService>()));
    }

    private static async Task WaitForScanIdleAsync(TncConfigViewModel vm)
    {
        for (var i = 0; i < 100 && vm.IsBluetoothScanning; i++)
            await Task.Delay(10);
        Assert.False(vm.IsBluetoothScanning);
    }

    private sealed class FakeBluetoothCatalog : IBluetoothDeviceCatalog
    {
        private readonly IReadOnlyList<BluetoothDeviceInfo> _devices;

        public FakeBluetoothCatalog(IReadOnlyList<BluetoothDeviceInfo> devices) =>
            _devices = devices;

        public int ListDevicesAsyncCallCount { get; private set; }

        public IReadOnlyList<BluetoothDeviceInfo> ListDevices() => _devices;

        public Task<IReadOnlyList<BluetoothDeviceInfo>> ListDevicesAsync(
            CancellationToken cancellationToken = default)
        {
            ListDevicesAsyncCallCount++;
            return Task.FromResult(_devices);
        }
    }
}
