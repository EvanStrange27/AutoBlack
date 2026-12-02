using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

namespace AutoBlack
{
    // The pairing profile follows Watch Unlock Windows. See THIRD_PARTY_NOTICES.md.
    internal static class WatchPairing
    {
        private static readonly Guid HeartRate = new Guid("0000180d-0000-1000-8000-00805f9b34fb");
        private static readonly Guid Measurement = new Guid("00002a37-0000-1000-8000-00805f9b34fb");
        private static readonly Guid SensorLocation = new Guid("00002a38-0000-1000-8000-00805f9b34fb");

        internal static async Task<GattServiceProvider> Create(CancellationToken token)
        {
            GattServiceProviderResult service = await GattServiceProvider.CreateAsync(HeartRate).AsTask(token);
            if (service.Error != BluetoothError.Success)
                throw new InvalidOperationException("无法创建配对服务 (" + service.Error + ")。");

            GattServiceProvider provider = service.ServiceProvider;
            await AddCharacteristic(provider.Service, Measurement, GattCharacteristicProperties.Read |
                GattCharacteristicProperties.Notify, new byte[] { 0, 0 }, token);
            await AddCharacteristic(provider.Service, SensorLocation, GattCharacteristicProperties.Read,
                new byte[] { 0 }, token);
            return provider;
        }

        private static async Task AddCharacteristic(GattLocalService service, Guid uuid,
            GattCharacteristicProperties properties, byte[] value, CancellationToken token)
        {
            using (var writer = new DataWriter())
            {
                writer.WriteBytes(value);
                var parameters = new GattLocalCharacteristicParameters
                {
                    CharacteristicProperties = properties,
                    ReadProtectionLevel = GattProtectionLevel.EncryptionRequired,
                    WriteProtectionLevel = GattProtectionLevel.EncryptionRequired,
                    StaticValue = writer.DetachBuffer()
                };
                GattLocalCharacteristicResult result = await service.CreateCharacteristicAsync(uuid, parameters).AsTask(token);
                if (result.Error != BluetoothError.Success)
                    throw new InvalidOperationException("无法配置配对服务 (" + result.Error + ")。");
            }
        }
    }
}
