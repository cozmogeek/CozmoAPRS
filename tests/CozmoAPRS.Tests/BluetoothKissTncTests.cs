using CozmoAPRS.Models.Settings;
using CozmoAPRS.Services.Tnc;
using CozmoAPRS.ViewModels;
using Xunit;

namespace CozmoAPRS.Tests;

public class BluetoothKissTncTests
{
    [Fact]
    public void TryApply_BluetoothMode_RequiresAddress()
    {
        var settings = TestSettings.Create();
        var catalog = new FakeBluetoothCatalog([]);
        var vm = new TncConfigViewModel(settings, catalog)
        {
            Mode = TncMode.BluetoothKiss,
            BluetoothAddress = string.Empty
        };

        Assert.False(vm.TryApply(out var error));
        Assert.Contains("Bluetooth", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TryApply_BluetoothMode_PersistsDeviceAndDoesNotRequireComPort()
    {
        var settings = TestSettings.Create();
        settings.Current.Tnc.ComPort = string.Empty;
        var catalog = new FakeBluetoothCatalog(
        [
            new BluetoothDeviceInfo
            {
                Address = "11:22:33:44:55:66",
                Name = "Mobilinkd TNC4",
                IsPaired = true
            }
        ]);

        var vm = new TncConfigViewModel(settings, catalog)
        {
            Mode = TncMode.BluetoothKiss,
            BluetoothAddress = "aa:bb:cc:dd:ee:ff",
            BluetoothDeviceName = "DigiRig BT",
            KissTxPort = 0,
            ComPort = string.Empty
        };

        Assert.True(vm.TryApply(out var error), error);
        Assert.Equal(TncMode.BluetoothKiss, settings.Current.Tnc.Mode);
        Assert.Equal("AA:BB:CC:DD:EE:FF", settings.Current.Tnc.BluetoothAddress);
        Assert.Equal("DigiRig BT", settings.Current.Tnc.BluetoothDeviceName);
        Assert.True(string.IsNullOrEmpty(settings.Current.Tnc.ComPort));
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
    public void RefreshBluetoothDevices_SelectsSavedAddress()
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
        Assert.NotNull(vm.SelectedBluetoothDevice);
        Assert.Equal("11:22:33:44:55:66", vm.SelectedBluetoothDevice!.Address);
        Assert.Equal(2, vm.BluetoothDevices.Count);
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

    private sealed class FakeBluetoothCatalog : IBluetoothDeviceCatalog
    {
        private readonly IReadOnlyList<BluetoothDeviceInfo> _devices;

        public FakeBluetoothCatalog(IReadOnlyList<BluetoothDeviceInfo> devices) =>
            _devices = devices;

        public IReadOnlyList<BluetoothDeviceInfo> ListDevices() => _devices;
    }
}
