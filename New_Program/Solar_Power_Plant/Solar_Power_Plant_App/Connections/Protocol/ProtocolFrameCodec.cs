using System.Buffers;
using System.Globalization;
using System.Text.Json;

namespace SolarPowerPlant.Connections.Protocol;

/// <summary>
/// UTF-8 JSON Lines framing with a CRC-32 (IEEE) over the canonical envelope without crc32.
/// Property order is fixed here and must be kept identical in the ESP8266 implementation.
/// Every frame ends with LF; CR before LF is ignored.
/// </summary>
public static class ProtocolFrameCodec
{
    public static byte[] Encode(ProtocolFrame frame)
    {
        var canonical = WriteEnvelope(frame, includeCrc: false, crc: 0);
        var crc = Crc32.Compute(canonical);
        var complete = WriteEnvelope(frame, includeCrc: true, crc);
        if (complete.Length + 1 > ProtocolFrame.MaximumFrameBytes)
            throw new InvalidDataException("Размер сообщения превышает допустимый предел протокола.");
        var result = new byte[complete.Length + 1];
        complete.CopyTo(result, 0);
        result[^1] = (byte)'\n';
        return result;
    }

    public static ProtocolFrame Decode(ReadOnlySpan<byte> utf8Json)
    {
        using var document = JsonDocument.Parse(utf8Json.ToArray());
        var root = document.RootElement;
        var version = root.GetProperty("v").GetInt32();
        var type = root.GetProperty("type").GetString() ?? throw new InvalidDataException("Не указан тип сообщения.");
        var messageId = root.GetProperty("id").GetString() ?? throw new InvalidDataException("Не указан ID сообщения.");
        var sequence = root.GetProperty("seq").GetInt64();
        var deviceId = root.GetProperty("device").GetString() ?? throw new InvalidDataException("Не указан ID устройства.");
        var timestampText = root.GetProperty("timestamp").GetString()
            ?? throw new InvalidDataException("Не указано время сообщения.");
        if (!timestampText.EndsWith("Z", StringComparison.Ordinal))
            throw new InvalidDataException("Время кадра должно быть передано в UTC с суффиксом Z.");
        var timestamp = DateTimeOffset.Parse(timestampText,
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
        var payload = root.GetProperty("payload").Clone();
        if (payload.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Payload должен быть JSON-объектом.");
        var crc = root.GetProperty("crc32").GetUInt32();

        if (version != ProtocolFrame.CurrentVersion)
            throw new InvalidDataException($"Неподдерживаемая версия протокола: {version}.");
        if (sequence < 0)
            throw new InvalidDataException("Sequence не может быть отрицательным.");
        if (type.Length is 0 or > 48 || messageId.Length is 0 or > 64 || deviceId.Length is 0 or > 64)
            throw new InvalidDataException("Недопустимая длина поля заголовка.");

        var frame = new ProtocolFrame(version, type, messageId, sequence, deviceId, timestamp, payload, crc);
        var expected = Crc32.Compute(WriteEnvelope(frame, includeCrc: false, crc: 0));
        if (expected != crc)
            throw new InvalidDataException("Контрольная сумма сообщения не совпадает.");
        return frame;
    }

    private static byte[] WriteEnvelope(ProtocolFrame frame, bool includeCrc, uint crc)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("v", frame.Version);
            writer.WriteString("type", frame.Type);
            writer.WriteString("id", frame.MessageId);
            writer.WriteNumber("seq", frame.Sequence);
            writer.WriteString("device", frame.DeviceId);
            writer.WriteString("timestamp", frame.TimestampUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            writer.WritePropertyName("payload");
            frame.Payload.WriteTo(writer);
            if (includeCrc)
                writer.WriteNumber("crc32", crc);
            writer.WriteEndObject();
        }
        return buffer.WrittenSpan.ToArray();
    }

    private static class Crc32
    {
        private static readonly uint[] Table = BuildTable();

        public static uint Compute(ReadOnlySpan<byte> bytes)
        {
            var crc = 0xFFFFFFFFu;
            foreach (var value in bytes)
                crc = Table[(int)((crc ^ value) & 0xFF)] ^ (crc >> 8);
            return ~crc;
        }

        private static uint[] BuildTable()
        {
            var table = new uint[256];
            for (var i = 0; i < table.Length; i++)
            {
                var value = (uint)i;
                for (var bit = 0; bit < 8; bit++)
                    value = (value & 1) != 0 ? 0xEDB88320u ^ (value >> 1) : value >> 1;
                table[i] = value;
            }
            return table;
        }
    }
}
