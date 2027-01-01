// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Source: .reference/TypeScript/tsc/internal/execute/incremental/snapshot.go
// and the upstream github.com/zeebo/xxh3 v1.1.0 dependency used by ComputeHash.
// The XXH3-128 translation retains the BSD-2-Clause notice recorded in
// Core/Bundled/NOTICE.txt. English documentation is part of the TypeScriptCS port.

using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace TypeScriptCS.Incremental;

/// <summary>Provides the upstream incremental-cache hashing algorithm.</summary>
internal static class IncrementalHash
{
    private const ulong Prime32_1 = 2654435761UL;
    private const ulong Prime32_2 = 2246822519UL;
    private const ulong Prime32_3 = 3266489917UL;
    private const ulong Prime64_1 = 11400714785074694791UL;
    private const ulong Prime64_2 = 14029467366897019727UL;
    private const ulong Prime64_3 = 1609587929392839161UL;
    private const ulong Prime64_4 = 9650029242287828579UL;
    private const ulong Prime64_5 = 2870177450012600261UL;

    private const int Stripe = 64;
    private const int Block = 1024;

    private const ulong Key64_000 = 0xbe4ba423396cfeb8UL;
    private const ulong Key64_008 = 0x1cad21f72c81017cUL;
    private const ulong Key64_016 = 0xdb979083e96dd4deUL;
    private const ulong Key64_024 = 0x1f67b3b7a4a44072UL;
    private const ulong Key64_032 = 0x78e5c0cc4ee679cbUL;
    private const ulong Key64_040 = 0x2172ffcc7dd05a82UL;
    private const ulong Key64_048 = 0x8e2443f7744608b8UL;
    private const ulong Key64_056 = 0x4c263a81e69035e0UL;
    private const ulong Key64_064 = 0xcb00c391bb52283cUL;
    private const ulong Key64_072 = 0xa32e531b8b65d088UL;
    private const ulong Key64_080 = 0x4ef90da297486471UL;
    private const ulong Key64_088 = 0xd8acdea946ef1938UL;
    private const ulong Key64_096 = 0x3f349ce33f76faa8UL;
    private const ulong Key64_104 = 0x1d4f0bc7c7bbdcf9UL;
    private const ulong Key64_112 = 0x3159b4cd4be0518aUL;
    private const ulong Key64_120 = 0x647378d9c97e9fc8UL;
    private const ulong Key64_128 = 0xc3ebd33483acc5eaUL;
    private const ulong Key64_136 = 0xeb6313faffa081c5UL;
    private const ulong Key64_144 = 0x49daf0b751dd0d17UL;
    private const ulong Key64_152 = 0x9e68d429265516d3UL;
    private const ulong Key64_160 = 0xfca1477d58be162bUL;
    private const ulong Key64_168 = 0xce31d07ad1b8f88fUL;
    private const ulong Key64_176 = 0x280416958f3acb45UL;
    private const ulong Key64_184 = 0x7e404bbbcafbd7afUL;

    private const ulong Key64_103 = 0x4f0bc7c7bbdcf93fUL;
    private const ulong Key64_111 = 0x59b4cd4be0518a1dUL;
    private const ulong Key64_119 = 0x7378d9c97e9fc831UL;
    private const ulong Key64_127 = 0xebd33483acc5ea64UL;
    private const ulong Key64_121 = 0xea647378d9c97e9fUL;
    private const ulong Key64_129 = 0xc5c3ebd33483acc5UL;
    private const ulong Key64_137 = 0x17eb6313faffa081UL;
    private const ulong Key64_145 = 0xd349daf0b751dd0dUL;
    private const ulong Key64_153 = 0x2b9e68d429265516UL;
    private const ulong Key64_161 = 0x8ffca1477d58be16UL;
    private const ulong Key64_169 = 0x45ce31d07ad1b8f8UL;
    private const ulong Key64_177 = 0xaf280416958f3acbUL;

    private const ulong Key64_011 = 0x6dd4de1cad21f72cUL;
    private const ulong Key64_019 = 0xa44072db979083e9UL;
    private const ulong Key64_027 = 0xe679cb1f67b3b7a4UL;
    private const ulong Key64_035 = 0xd05a8278e5c0cc4eUL;
    private const ulong Key64_043 = 0x4608b82172ffcc7dUL;
    private const ulong Key64_051 = 0x9035e08e2443f774UL;
    private const ulong Key64_059 = 0x52283c4c263a81e6UL;
    private const ulong Key64_067 = 0x65d088cb00c391bbUL;
    private const ulong Key64_117 = 0xd9c97e9fc83159b4UL;
    private const ulong Key64_125 = 0x3483acc5ea647378UL;
    private const ulong Key64_133 = 0xfaffa081c5c3ebd3UL;
    private const ulong Key64_141 = 0xb751dd0d17eb6313UL;
    private const ulong Key64_149 = 0x29265516d349daf0UL;
    private const ulong Key64_157 = 0x7d58be162b9e68d4UL;
    private const ulong Key64_165 = 0x7ad1b8f88ffca147UL;
    private const ulong Key64_173 = 0x958f3acb45ce31d0UL;

    private const uint Key32_000 = 0xbe4ba423U;
    private const uint Key32_004 = 0x396cfeb8U;
    private const uint Key32_008 = 0x1cad21f7U;
    private const uint Key32_012 = 0x2c81017cU;

    private static readonly byte[] Key =
    [
        0xb8, 0xfe, 0x6c, 0x39, 0x23, 0xa4, 0x4b, 0xbe,
        0x7c, 0x01, 0x81, 0x2c, 0xf7, 0x21, 0xad, 0x1c,
        0xde, 0xd4, 0x6d, 0xe9, 0x83, 0x90, 0x97, 0xdb,
        0x72, 0x40, 0xa4, 0xa4, 0xb7, 0xb3, 0x67, 0x1f,
        0xcb, 0x79, 0xe6, 0x4e, 0xcc, 0xc0, 0xe5, 0x78,
        0x82, 0x5a, 0xd0, 0x7d, 0xcc, 0xff, 0x72, 0x21,
        0xb8, 0x08, 0x46, 0x74, 0xf7, 0x43, 0x24, 0x8e,
        0xe0, 0x35, 0x90, 0xe6, 0x81, 0x3a, 0x26, 0x4c,
        0x3c, 0x28, 0x52, 0xbb, 0x91, 0xc3, 0x00, 0xcb,
        0x88, 0xd0, 0x65, 0x8b, 0x1b, 0x53, 0x2e, 0xa3,
        0x71, 0x64, 0x48, 0x97, 0xa2, 0x0d, 0xf9, 0x4e,
        0x38, 0x19, 0xef, 0x46, 0xa9, 0xde, 0xac, 0xd8,
        0xa8, 0xfa, 0x76, 0x3f, 0xe3, 0x9c, 0x34, 0x3f,
        0xf9, 0xdc, 0xbb, 0xc7, 0xc7, 0x0b, 0x4f, 0x1d,
        0x8a, 0x51, 0xe0, 0x4b, 0xcd, 0xb4, 0x59, 0x31,
        0xc8, 0x9f, 0x7e, 0xc9, 0xd9, 0x78, 0x73, 0x64,
        0xea, 0xc5, 0xac, 0x83, 0x34, 0xd3, 0xeb, 0xc3,
        0xc5, 0x81, 0xa0, 0xff, 0xfa, 0x13, 0x63, 0xeb,
        0x17, 0x0d, 0xdd, 0x51, 0xb7, 0xf0, 0xda, 0x49,
        0xd3, 0x16, 0x55, 0x26, 0x29, 0xd4, 0x68, 0x9e,
        0x2b, 0x16, 0xbe, 0x58, 0x7d, 0x47, 0xa1, 0xfc,
        0x8f, 0xf8, 0xb8, 0xd1, 0x7a, 0xd0, 0x31, 0xce,
        0x45, 0xcb, 0x3a, 0x8f, 0x95, 0x16, 0x04, 0x28,
        0xaf, 0xd7, 0xfb, 0xca, 0xbb, 0x4b, 0x40, 0x7e,
    ];

    private static readonly ulong[] ScrambleKeys =
    [
        Key64_128, Key64_136, Key64_144, Key64_152,
        Key64_160, Key64_168, Key64_176, Key64_184,
    ];

    /// <summary>Computes the canonical 128-bit XXH3 hex digest with optional text suffix.</summary>
    internal static string ComputeHash(string text, bool hashWithText)
    {
        (ulong hi, ulong lo) = Hash128(Encoding.UTF8.GetBytes(text));
        string hash = hi.ToString("x16", CultureInfo.InvariantCulture) +
            lo.ToString("x16", CultureInfo.InvariantCulture);
        return hashWithText ? hash + "-" + text : hash;
    }

    private static (ulong Hi, ulong Lo) Hash128(ReadOnlySpan<byte> input)
    {
        int length = input.Length;
        ulong hi = 0;
        ulong lo = 0;

        if (length <= 16)
        {
            switch (length)
            {
                case > 8:
                {
                    ulong bitflipLo = Key64_032 ^ Key64_040;
                    ulong bitflipHi = Key64_048 ^ Key64_056;
                    ulong inputLo = ReadU64(input, 0);
                    ulong inputHi = ReadU64(input, length - 8);
                    (ulong m128Hi, ulong m128Lo) = Mul64(inputLo ^ inputHi ^ bitflipLo, Prime64_1);
                    m128Lo += (ulong)(length - 1) << 54;
                    inputHi ^= bitflipHi;
                    m128Hi += inputHi + (ulong)(uint)inputHi * (Prime32_2 - 1);
                    m128Lo ^= BinaryPrimitives.ReverseEndianness(m128Hi);
                    (hi, lo) = Mul64(m128Lo, Prime64_2);
                    hi += m128Hi * Prime64_2;
                    return (Xxh3Avalanche(hi), Xxh3Avalanche(lo));
                }
                case > 3:
                {
                    const ulong bitflip = Key64_016 ^ Key64_024;
                    uint inputLo = ReadU32(input, 0);
                    uint inputHi = ReadU32(input, length - 4);
                    ulong input64 = inputLo + ((ulong)inputHi << 32);
                    ulong keyed = input64 ^ bitflip;
                    (hi, lo) = Mul64(keyed, Prime64_1 + ((ulong)(uint)length << 2));
                    hi += lo << 1;
                    lo ^= hi >> 3;
                    lo ^= lo >> 35;
                    lo *= 0x9fb21c651e98df25UL;
                    lo ^= lo >> 28;
                    hi = Xxh3Avalanche(hi);
                    return (hi, lo);
                }
                case 3:
                {
                    ulong c12 = ReadU16(input, 0);
                    ulong c3 = input[2];
                    lo = (c12 << 16) + c3 + (3UL << 8);
                    break;
                }
                case > 1:
                {
                    ulong c12 = ReadU16(input, 0);
                    lo = ((c12 * ((1UL << 24) + 1)) >> 8) + (2UL << 8);
                    break;
                }
                case 1:
                {
                    ulong c1 = input[0];
                    lo = c1 * ((1UL << 24) + (1UL << 16) + 1) + (1UL << 8);
                    break;
                }
                default:
                    return (0x99aa06d3014798d8UL, 0x6001c324468d497fUL);
            }

            hi = BitOperations.RotateLeft(BinaryPrimitives.ReverseEndianness((uint)lo), 13);
            lo ^= (ulong)(Key32_000 ^ Key32_004);
            hi ^= (ulong)(Key32_008 ^ Key32_012);
            lo = Xxh64AvalancheSmall(lo);
            hi = Xxh64AvalancheSmall(hi);
            return (hi, lo);
        }

        if (length <= 128)
        {
            lo = (ulong)(uint)length * Prime64_1;
            if (length > 32)
            {
                if (length > 64)
                {
                    if (length > 96)
                    {
                        ulong in8 = ReadU64(input, length - (8 * 8));
                        ulong in7 = ReadU64(input, length - (7 * 8));
                        ulong i6 = ReadU64(input, 6 * 8);
                        ulong i7 = ReadU64(input, 7 * 8);
                        hi += MulFold64(in8 ^ Key64_112, in7 ^ Key64_120);
                        hi ^= i6 + i7;
                        lo += MulFold64(i6 ^ Key64_096, i7 ^ Key64_104);
                        lo ^= in8 + in7;
                    }

                    ulong in6 = ReadU64(input, length - (6 * 8));
                    ulong in5 = ReadU64(input, length - (5 * 8));
                    ulong i4 = ReadU64(input, 4 * 8);
                    ulong i5 = ReadU64(input, 5 * 8);
                    hi += MulFold64(in6 ^ Key64_080, in5 ^ Key64_088);
                    hi ^= i4 + i5;
                    lo += MulFold64(i4 ^ Key64_064, i5 ^ Key64_072);
                    lo ^= in6 + in5;
                }

                ulong in4 = ReadU64(input, length - (4 * 8));
                ulong in3 = ReadU64(input, length - (3 * 8));
                ulong i2 = ReadU64(input, 2 * 8);
                ulong i3 = ReadU64(input, 3 * 8);
                hi += MulFold64(in4 ^ Key64_048, in3 ^ Key64_056);
                hi ^= i2 + i3;
                lo += MulFold64(i2 ^ Key64_032, i3 ^ Key64_040);
                lo ^= in4 + in3;
            }

            ulong in2 = ReadU64(input, length - (2 * 8));
            ulong in1 = ReadU64(input, length - 8);
            ulong i0 = ReadU64(input, 0);
            ulong i1 = ReadU64(input, 8);
            hi += MulFold64(in2 ^ Key64_016, in1 ^ Key64_024);
            hi ^= i0 + i1;
            lo += MulFold64(i0 ^ Key64_000, i1 ^ Key64_008);
            lo ^= in2 + in1;

            ulong newHi = (lo * Prime64_1) + (hi * Prime64_4) + ((ulong)(uint)length * Prime64_2);
            ulong newLo = hi + lo;
            return (unchecked(0UL - Xxh3Avalanche(newHi)), Xxh3Avalanche(newLo));
        }

        if (length <= 240)
        {
            lo = (ulong)(uint)length * Prime64_1;
            AccumulateFour(input, 0, Key64_000, Key64_008, Key64_016, Key64_024, ref lo, ref hi);
            AccumulateFour(input, 32, Key64_032, Key64_040, Key64_048, Key64_056, ref lo, ref hi);
            AccumulateFour(input, 64, Key64_064, Key64_072, Key64_080, Key64_088, ref lo, ref hi);
            AccumulateFour(input, 96, Key64_096, Key64_104, Key64_112, Key64_120, ref lo, ref hi);

            hi = Xxh3Avalanche(hi);
            lo = Xxh3Avalanche(lo);

            int top = length & ~31;
            for (int i = 4 * 32; i < top; i += 32)
            {
                ulong i0 = ReadU64(input, i);
                ulong i1 = ReadU64(input, i + 8);
                ulong i2 = ReadU64(input, i + 16);
                ulong i3 = ReadU64(input, i + 24);
                ulong k0 = ReadU64(Key, i - 125);
                ulong k1 = ReadU64(Key, i - 117);
                ulong k2 = ReadU64(Key, i - 109);
                ulong k3 = ReadU64(Key, i - 101);
                hi += MulFold64(i2 ^ k2, i3 ^ k3);
                hi ^= i0 + i1;
                lo += MulFold64(i0 ^ k0, i1 ^ k1);
                lo ^= i2 + i3;
            }

            ulong j0 = ReadU64(input, length - 32);
            ulong j1 = ReadU64(input, length - 24);
            ulong j2 = ReadU64(input, length - 16);
            ulong j3 = ReadU64(input, length - 8);
            hi += MulFold64(j0 ^ Key64_119, j1 ^ Key64_127);
            hi ^= j2 + j3;
            lo += MulFold64(j2 ^ Key64_103, j3 ^ Key64_111);
            lo ^= j0 + j1;

            ulong newHi = (lo * Prime64_1) + (hi * Prime64_4) + ((ulong)(uint)length * Prime64_2);
            ulong newLo = hi + lo;
            return (unchecked(0UL - Xxh3Avalanche(newHi)), Xxh3Avalanche(newLo));
        }

        lo = (ulong)(uint)length * Prime64_1;
        hi = ~((ulong)(uint)length * Prime64_2);
        ulong[] accs =
        [
            Prime32_3, Prime64_1, Prime64_2, Prime64_3,
            Prime64_4, Prime32_2, Prime64_5, Prime32_1,
        ];
        AccumulateScalar(accs, input, (ulong)length);

        lo += MulFold64(accs[0] ^ Key64_011, accs[1] ^ Key64_019);
        hi += MulFold64(accs[0] ^ Key64_117, accs[1] ^ Key64_125);
        lo += MulFold64(accs[2] ^ Key64_027, accs[3] ^ Key64_035);
        hi += MulFold64(accs[2] ^ Key64_133, accs[3] ^ Key64_141);
        lo += MulFold64(accs[4] ^ Key64_043, accs[5] ^ Key64_051);
        hi += MulFold64(accs[4] ^ Key64_149, accs[5] ^ Key64_157);
        lo += MulFold64(accs[6] ^ Key64_059, accs[7] ^ Key64_067);
        hi += MulFold64(accs[6] ^ Key64_165, accs[7] ^ Key64_173);
        return (Xxh3Avalanche(hi), Xxh3Avalanche(lo));
    }

    private static void AccumulateFour(
        ReadOnlySpan<byte> input,
        int offset,
        ulong key0,
        ulong key1,
        ulong key2,
        ulong key3,
        ref ulong lo,
        ref ulong hi)
    {
        ulong i0 = ReadU64(input, offset);
        ulong i1 = ReadU64(input, offset + 8);
        ulong i2 = ReadU64(input, offset + 16);
        ulong i3 = ReadU64(input, offset + 24);
        hi += MulFold64(i2 ^ key2, i3 ^ key3);
        hi ^= i0 + i1;
        lo += MulFold64(i0 ^ key0, i1 ^ key1);
        lo ^= i2 + i3;
    }

    private static void AccumulateScalar(ulong[] accs, ReadOnlySpan<byte> input, ulong length)
    {
        int inputOffset = 0;
        int keyOffset = 0;
        ulong remaining = length;
        while (remaining > Block)
        {
            keyOffset = 0;
            for (int stripe = 0; stripe < 16; stripe++)
            {
                AccumulateStripe(accs, input, inputOffset, keyOffset);
                remaining -= Stripe;
                if (remaining > 0)
                {
                    inputOffset += Stripe;
                    keyOffset += 8;
                }
            }

            for (int index = 0; index < accs.Length; index++)
            {
                accs[index] ^= accs[index] >> 47;
                accs[index] ^= ScrambleKeys[index];
                accs[index] *= Prime32_1;
            }
        }

        if (remaining > 0)
        {
            ulong completeStripes = (remaining - 1) / Stripe;
            keyOffset = 0;
            for (ulong stripe = 0; stripe < completeStripes; stripe++)
            {
                AccumulateStripe(accs, input, inputOffset, keyOffset);
                remaining -= Stripe;
                if (remaining > 0)
                {
                    inputOffset += Stripe;
                    keyOffset += 8;
                }
            }

            if (remaining > 0)
            {
                inputOffset -= Stripe - (int)remaining;
                AccumulateLastStripe(accs, input, inputOffset);
            }
        }
    }

    private static void AccumulateStripe(ulong[] accs, ReadOnlySpan<byte> input, int inputOffset, int keyOffset)
    {
        for (int offset = 0; offset < 8; offset += 2)
        {
            ulong dv0 = ReadU64(input, inputOffset + (8 * offset));
            ulong dk0 = dv0 ^ ReadU64(Key, keyOffset + (8 * offset));
            ulong ac1 = dv0;
            ulong ac0 = (ulong)(uint)dk0 * (dk0 >> 32);

            ulong dv1 = ReadU64(input, inputOffset + (8 * offset) + 8);
            ulong dk1 = dv1 ^ ReadU64(Key, keyOffset + (8 * offset) + 8);
            ac0 += dv1;
            ac1 += (ulong)(uint)dk1 * (dk1 >> 32);

            accs[offset] += ac0;
            accs[offset + 1] += ac1;
        }
    }

    private static void AccumulateLastStripe(ulong[] accs, ReadOnlySpan<byte> input, int inputOffset)
    {
        ulong dv0 = ReadU64(input, inputOffset);
        ulong dk0 = dv0 ^ Key64_121;
        accs[1] += dv0;
        accs[0] += (ulong)(uint)dk0 * (dk0 >> 32);

        ulong dv1 = ReadU64(input, inputOffset + 8);
        ulong dk1 = dv1 ^ Key64_129;
        accs[0] += dv1;
        accs[1] += (ulong)(uint)dk1 * (dk1 >> 32);

        ulong dv2 = ReadU64(input, inputOffset + 16);
        ulong dk2 = dv2 ^ Key64_137;
        accs[3] += dv2;
        accs[2] += (ulong)(uint)dk2 * (dk2 >> 32);

        ulong dv3 = ReadU64(input, inputOffset + 24);
        ulong dk3 = dv3 ^ Key64_145;
        accs[2] += dv3;
        accs[3] += (ulong)(uint)dk3 * (dk3 >> 32);

        ulong dv4 = ReadU64(input, inputOffset + 32);
        ulong dk4 = dv4 ^ Key64_153;
        accs[5] += dv4;
        accs[4] += (ulong)(uint)dk4 * (dk4 >> 32);

        ulong dv5 = ReadU64(input, inputOffset + 40);
        ulong dk5 = dv5 ^ Key64_161;
        accs[4] += dv5;
        accs[5] += (ulong)(uint)dk5 * (dk5 >> 32);

        ulong dv6 = ReadU64(input, inputOffset + 48);
        ulong dk6 = dv6 ^ Key64_169;
        accs[7] += dv6;
        accs[6] += (ulong)(uint)dk6 * (dk6 >> 32);

        ulong dv7 = ReadU64(input, inputOffset + 56);
        ulong dk7 = dv7 ^ Key64_177;
        accs[6] += dv7;
        accs[7] += (ulong)(uint)dk7 * (dk7 >> 32);
    }

    private static (ulong Hi, ulong Lo) Mul64(ulong left, ulong right)
    {
        UInt128 product = (UInt128)left * right;
        return ((ulong)(product >> 64), (ulong)product);
    }

    private static ulong MulFold64(ulong left, ulong right)
    {
        (ulong hi, ulong lo) = Mul64(left, right);
        return hi ^ lo;
    }

    private static ulong Xxh3Avalanche(ulong value)
    {
        value ^= value >> 37;
        value *= 0x165667919e3779f9UL;
        value ^= value >> 32;
        return value;
    }

    private static ulong Xxh64AvalancheSmall(ulong value)
    {
        value *= Prime64_2;
        value ^= value >> 29;
        value *= Prime64_3;
        value ^= value >> 32;
        return value;
    }

    private static ushort ReadU16(ReadOnlySpan<byte> input, int offset) =>
        BinaryPrimitives.ReadUInt16LittleEndian(input.Slice(offset, 2));

    private static uint ReadU32(ReadOnlySpan<byte> input, int offset) =>
        BinaryPrimitives.ReadUInt32LittleEndian(input.Slice(offset, 4));

    private static ulong ReadU64(ReadOnlySpan<byte> input, int offset) =>
        BinaryPrimitives.ReadUInt64LittleEndian(input.Slice(offset, 8));
}
