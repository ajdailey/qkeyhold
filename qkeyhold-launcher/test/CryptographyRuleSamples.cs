using System.Numerics;
using System.Runtime.Intrinsics;
using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Crypto.Engines;

namespace QKeyhold.Launcher.Tests;

/// <summary>
/// Code that breaks the rules of <see cref="CryptographyRules"/> and never runs. The first word of a
/// name is the rule it breaks; <c>Allowed</c> breaks none.
/// </summary>
internal static class CryptographyRuleSamples
{
    internal static uint OwnRotation(uint number) => BitOperations.RotateLeft(number, 7);

    internal static ulong OwnRotationOfTheNumber(ulong number) => ulong.RotateRight(number, 24);

    internal static uint OwnShifts(uint number) => (number << 7) | (number >> 25);

    internal static int OwnSignedShifts(int number) => (number << 7) | ((number >> 25) & 127);

    internal static byte OwnShiftsOf8Bits(byte number) => (byte)((number << 1) | (number >> 7));

    internal static ushort OwnShiftsOf16Bits(ushort number) =>
        (ushort)((number << 3) | (number >> 13));

    internal static async Task<byte> OwnShiftsOf8BitsInAsync(byte number)
    {
        await Task.Yield();
        return (byte)((number << 3) | (number >> 5));
    }

    internal static T OwnRotationOfAnyNumber<T>(T number)
        where T : IBinaryInteger<T> => T.RotateLeft(number, 7);

    internal static async Task<ulong> OwnShiftsInAsync(ulong number)
    {
        await Task.Yield();
        return (number << 1) ^ (number >> 63);
    }

    internal static async Task<uint> OwnRotationInAsync(uint number)
    {
        await Task.Yield();
        return BitOperations.RotateRight(number, 16);
    }

    internal static Func<Vector128<uint>, Vector128<uint>> OwnVectorInLambda() =>
        value => Vector128.Shuffle(value, Vector128.Create(1u, 2, 3, 0));

    internal static Vector128<byte> OwnByteShuffle(Vector128<byte> value) =>
        Vector128.Shuffle(value, Vector128<byte>.Zero);

    internal static Func<Vector128<sbyte>, Vector128<sbyte>> OwnByteShuffleInLambda() =>
        value => Vector128.Shuffle(value, Vector128<sbyte>.Zero);

    internal static Type[] NamesAlgorithms() =>
        [typeof(OwnHash), typeof(OwnRandom), typeof(OwnTransform)];

    internal static object LibraryCall() => new Blake2bDigest(512);

    internal static async Task<object> LibraryCallInAsync()
    {
        await Task.Yield();
        return new ChaCha7539Engine();
    }

    internal static byte[] AllowedHash(byte[] bytes) => SHA256.HashData(bytes);

    internal static uint AllowedShifts(uint number) => (number << 8) | (number >> 16);

    private sealed class OwnHash : HashAlgorithm
    {
        public override void Initialize() { }

        protected override void HashCore(byte[] array, int ibStart, int cbSize) { }

        protected override byte[] HashFinal() => [];
    }

    private sealed class OwnRandom : RandomNumberGenerator
    {
        public override void GetBytes(byte[] data) { }
    }

    private sealed class OwnTransform : ICryptoTransform
    {
        public bool CanReuseTransform => false;

        public bool CanTransformMultipleBlocks => false;

        public int InputBlockSize => 1;

        public int OutputBlockSize => 1;

        public int TransformBlock(
            byte[] inputBuffer,
            int inputOffset,
            int inputCount,
            byte[] outputBuffer,
            int outputOffset
        ) => 0;

        public byte[] TransformFinalBlock(byte[] inputBuffer, int inputOffset, int inputCount) =>
            [];

        public void Dispose() { }
    }
}
