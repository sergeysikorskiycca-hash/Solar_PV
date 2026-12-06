using System.Buffers;
using System.IO;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace SolarPowerPlant.Connections.Protocol;

/// <summary>
/// Compact UTF-8 JSON Lines framing. CRC-32/IEEE covers the exact bytes of the JSON
/// object without the final crc32 property, with the closing brace restored.
/// The crc32 property is always last.
/// </summary>
public static class ProtocolFrameCodec
{
    private static readonly byte[] CrcMarker = Encoding.ASCII.GetBytes(",\"crc32\":");

    public static byte[] Encode(ProtocolFrame frame)
    {
        if (frame.Version != ProtocolFrame.CurrentVersion)
            throw new InvalidDataException("Неподдерживаемая версия протокола.");
        if (string.IsNullOrWhiteSpace(frame.Type) || frame.Type.Length > 48
            || string.IsNullOrWhiteSpace(frame.MessageId) || frame.MessageId.Length > 64
            || string.IsNullOrWhiteSpace(frame.DeviceId) || frame.DeviceId.Length > 64
            || frame.Sequence < 0 || frame.Payload.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Некорректный заголовок или payload сообщения.");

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
        if (utf8Json.Length == 0 || utf8Json.Length + 1 > ProtocolFrame.MaximumFrameBytes
            || utf8Json[^1] != (byte)'}')
            throw new InvalidDataException("Некорректная длина или окончание кадра.");

        using var document = JsonDocument.Parse(utf8Json.ToArray());
        var root = document.RootElement;
        var version = root.GetProperty("v").GetInt32();
        var type = root.GetProperty("type").GetString() ?? throw new InvalidDataException("Не указан тип сообщения.");
        var messageId = root.GetProperty("id").GetString() ?? throw new InvalidDataException("Не указан ID сообщения.");
        var sequence = root.GetProperty("seq").GetInt64();
        var deviceId = root.GetProperty("device").GetString() ?? throw new InvalidDataException("Не указан ID устройства.");
        var timestampText = root.GetProperty("timestamp").GetString()
            ?? throw new InvalidDataException("Не указано время сообщения.");
        var timestamp = DateTimeOffset.Parse(timestampText,
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
        var payload = root.GetProperty("payload").Clone();
        var crc = root.GetProperty("crc32").GetUInt32();

        if (version != ProtocolFrame.CurrentVersion)
            throw new InvalidDataException($"Неподдерживаемая версия протокола: {version}.");
        if (sequence < 0)
            throw new InvalidDataException("Sequence не может быть отрицательным.");
        if (type.Length is 0 or > 48 || messageId.Length is 0 or > 64 || deviceId.Length is 0 or > 64)
            throw new InvalidDataException("Недопустимая длина поля заголовка.");
        if (!timestampText.EndsWith("Z", StringComparison.Ordinal))
            throw new InvalidDataException("Время кадра должно быть передано в UTC с суффиксом Z.");
        if (payload.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Payload должен быть JSON-объектом.");

        var markerIndex = FindCrcMarker(utf8Json);
        var crcBytes = Encoding.ASCII.GetBytes(crc.ToString(CultureInfo.InvariantCulture));
        if (markerIndex <= 0
            || markerIndex + CrcMarker.Length + crcBytes.Length != utf8Json.Length - 1
            || !utf8Json.Slice(markerIndex + CrcMarker.Length, crcBytes.Length).SequenceEqual(crcBytes))
            throw new InvalidDataException("Поле crc32 отсутствует, повреждено или расположено не последним.");
        var canonical = new byte[markerIndex + 1];
        utf8Json[..markerIndex].CopyTo(canonical);
        canonical[^1] = (byte)'}';
        if (Crc32.Compute(canonical) != crc)
            throw new InvalidDataException("Контрольная сумма сообщения не совпадает.");

        return new ProtocolFrame(version, type, messageId, sequence, deviceId, timestamp, payload, crc);
    }

    private static int FindCrcMarker(ReadOnlySpan<byte> bytes)
    {
        var found = -1;
        for (var i = 0; i <= bytes.Length - CrcMarker.Length; i++)
        {
            if (!bytes.Slice(i, CrcMarker.Length).SequenceEqual(CrcMarker))
                continue;
            if (found >= 0)
                throw new InvalidDataException("Поле crc32 указано более одного раза.");
            found = i;
        }
        return found;
    }

    private static byte[] WriteEnvelope(ProtocolFrame frame, bool includeCrc, uint crc)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("v", frame.Version);
            writer.WriteString("type", frame.Type);
            writer.WriteString("id", frame.MessageId);
            writer.WriteNumber("seq", frame.Sequence);
            writer.WriteString("device", frame.DeviceId);
            writer.WriteString("timestamp", frame.TimestampUtc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture));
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
