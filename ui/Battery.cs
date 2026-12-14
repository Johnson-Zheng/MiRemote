using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Foundation;
using Windows.Storage.Streams;

namespace MiRemote;

public sealed partial class MainWindow
{
    private static int batteryInFlight;

    private static async Task<T> BatteryWait<T>(IAsyncOperation<T> operation)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        return await operation.AsTask(timeout.Token).WaitAsync(TimeSpan.FromSeconds(5));
    }

    private static int? BatteryValue(object? value)
    {
        long? percent = value switch {
            byte n => n, sbyte n => n, short n => n, ushort n => n,
            int n => n, uint n => n, long n => n,
            ulong n when n <= 100 => (long)n,
            _ => null
        };
        return percent is >= 0 and <= 100 ? (int)percent.Value : null;
    }

    private static int? GattBattery(GattReadResult? result)
    {
        if (result?.Status != GattCommunicationStatus.Success || result.Value == null || result.Value.Length != 1)
            return null;
        using var reader = DataReader.FromBuffer(result.Value);
        int value = reader.ReadByte();
        return value <= 100 ? value : null;
    }

    private static async Task<(int? percent, string note)> ReadBatteryAsync()
    {
        if (Interlocked.CompareExchange(ref batteryInFlight, 1, 0) != 0)
            return (null, "电量查询正在进行");
        try
        {
            var selector = BluetoothLEDevice.GetDeviceSelectorFromPairingState(true);
            var list = await BatteryWait(DeviceInformation.FindAllAsync(selector,
                new[] { "System.Devices.BatteryLife" }));
            string[] accepted = { "mi rc", "xiaomi bluetooth remote 2 pro", "小米蓝牙语音遥控器" };
            var devices = list.Where(d => accepted.Contains(d.Name.Trim(), StringComparer.OrdinalIgnoreCase)).ToArray();
            if (devices.Length == 0) return (null, "未找到已配对的遥控器");
            if (devices.Length != 1) return (null, "发现多台已配对遥控器，无法确定电量所属设备");

            var selected = devices[0];
            if (selected.Properties.TryGetValue("System.Devices.BatteryLife", out var property))
            {
                var systemValue = BatteryValue(property);
                if (systemValue.HasValue) return (systemValue, "Windows 系统记录，数值可能为缓存");
            }

            using var device = await BatteryWait(BluetoothLEDevice.FromIdAsync(selected.Id));
            if (device == null) return (null, "无法读取遥控器设备信息");
            if (device.ConnectionStatus != BluetoothConnectionStatus.Connected)
                return (null, "遥控器未连接，连接后可检查电量");

            var services = await BatteryWait(device.GetGattServicesForUuidAsync(
                GattServiceUuids.Battery, BluetoothCacheMode.Cached));
            if (services.Status != GattCommunicationStatus.Success || services.Services.Count != 1)
                return (null, "Windows 没有该设备的电池服务缓存");
            using var service = services.Services[0];
            var characteristics = await BatteryWait(service.GetCharacteristicsForUuidAsync(
                GattCharacteristicUuids.BatteryLevel, BluetoothCacheMode.Cached));
            if (characteristics.Status != GattCommunicationStatus.Success || characteristics.Characteristics.Count != 1)
                return (null, "Windows 没有该设备的电量特征缓存");
            var characteristic = characteristics.Characteristics[0];
            if (device.ConnectionStatus != BluetoothConnectionStatus.Connected)
                return (null, "遥控器已断开，请重新连接后查看电量");

            try
            {
                var current = GattBattery(await BatteryWait(characteristic.ReadValueAsync(BluetoothCacheMode.Uncached)));
                if (current.HasValue) return (current, "已连接，刚刚读取");
            }
            catch (Exception error) when (error is OperationCanceledException or TimeoutException or System.Runtime.InteropServices.COMException)
            {
                // A cached value remains useful when the live read is unavailable.
            }
            try
            {
                var cached = GattBattery(await BatteryWait(characteristic.ReadValueAsync(BluetoothCacheMode.Cached)));
                if (cached.HasValue) return (cached, "Windows 缓存值，实时读取未成功");
            }
            catch (Exception error) when (error is OperationCanceledException or TimeoutException or System.Runtime.InteropServices.COMException)
            {
            }
            return (null, "当前电量不可用，请唤醒遥控器后重试");
        }
        catch (Exception error) when (error is OperationCanceledException or TimeoutException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            return (null, "电量查询失败或超时，请检查蓝牙连接");
        }
        finally
        {
            Interlocked.Exchange(ref batteryInFlight, 0);
        }
    }
}
