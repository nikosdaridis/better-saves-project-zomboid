using System.Buffers.Binary;

namespace BetterSaves.Capture;

internal static class Crc32
{
    private const uint REFLECTED_POLYNOMIAL = 0xEDB88320;
    private const int TABLE_COUNT = 8;
    private const int TABLE_LENGTH = 256;
    private const int BITS_PER_BYTE = 8;
    private const uint LOW_BYTE_MASK = 0xFF;
    private const int BYTES_PER_STEP = 8;

    private static readonly uint[] TABLES = BuildTables();

    public static uint Compute(ReadOnlySpan<byte> data) => Append(0, data);

    public static uint Append(uint checksum, ReadOnlySpan<byte> data)
    {
        uint[] tables = TABLES;
        uint value = ~checksum;

        while (data.Length >= BYTES_PER_STEP)
        {
            uint lowWord = BinaryPrimitives.ReadUInt32LittleEndian(data) ^ value;
            uint highWord = BinaryPrimitives.ReadUInt32LittleEndian(data[sizeof(uint)..]);

            value = tables[(7 * TABLE_LENGTH) + (lowWord & LOW_BYTE_MASK)]
                ^ tables[(6 * TABLE_LENGTH) + ((lowWord >> 8) & LOW_BYTE_MASK)]
                ^ tables[(5 * TABLE_LENGTH) + ((lowWord >> 16) & LOW_BYTE_MASK)]
                ^ tables[(4 * TABLE_LENGTH) + (lowWord >> 24)]
                ^ tables[(3 * TABLE_LENGTH) + (highWord & LOW_BYTE_MASK)]
                ^ tables[(2 * TABLE_LENGTH) + ((highWord >> 8) & LOW_BYTE_MASK)]
                ^ tables[TABLE_LENGTH + ((highWord >> 16) & LOW_BYTE_MASK)]
                ^ tables[highWord >> 24];

            data = data[BYTES_PER_STEP..];
        }

        foreach (byte dataByte in data)
        {
            value = tables[(value ^ dataByte) & LOW_BYTE_MASK] ^ (value >> BITS_PER_BYTE);
        }

        return ~value;
    }

    private static uint[] BuildTables()
    {
        uint[] tables = new uint[TABLE_COUNT * TABLE_LENGTH];

        for (uint byteValue = 0; byteValue < TABLE_LENGTH; byteValue++)
        {
            uint entry = byteValue;

            for (int bitIndex = 0; bitIndex < BITS_PER_BYTE; bitIndex++)
            {
                entry = (entry & 1) != 0 ? (entry >> 1) ^ REFLECTED_POLYNOMIAL : entry >> 1;
            }

            tables[byteValue] = entry;
        }

        // Table k gives the effect of a byte followed by k zero bytes, which is what lets one step take eight bytes.
        for (int tableIndex = 1; tableIndex < TABLE_COUNT; tableIndex++)
        {
            for (int byteValue = 0; byteValue < TABLE_LENGTH; byteValue++)
            {
                uint previous = tables[((tableIndex - 1) * TABLE_LENGTH) + byteValue];
                tables[(tableIndex * TABLE_LENGTH) + byteValue] = (previous >> BITS_PER_BYTE) ^ tables[previous & LOW_BYTE_MASK];
            }
        }

        return tables;
    }
}
