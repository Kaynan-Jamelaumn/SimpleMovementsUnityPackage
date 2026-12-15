using System;
using System.Security.Cryptography;
using System.Text;

namespace GameNet.Security
{
    /// <summary>A source of random bytes the security code asks for (so tests can supply a deterministic one).</summary>
    public interface IRandomSource
    {
        void GetBytes(byte[] buffer);
    }

    /// <summary>The operating system's cryptographic random number generator. Thread-safe.</summary>
    public sealed class SystemRandom : IRandomSource
    {
        public static readonly SystemRandom Instance = new SystemRandom();

        private readonly RandomNumberGenerator rng = RandomNumberGenerator.Create();
        private readonly object gate = new object();

        public void GetBytes(byte[] buffer)
        {
            if (buffer == null)
                throw new ArgumentNullException(nameof(buffer));
            lock (gate)
                rng.GetBytes(buffer);
        }

        /// <summary><paramref name="count"/> fresh random bytes.</summary>
        public static byte[] Bytes(int count)
        {
            var b = new byte[count];
            Instance.GetBytes(b);
            return b;
        }
    }

    /// <summary>
    /// A repeatable generator for TESTS ONLY (SHA-256 in counter mode over a seed). Never use it for keys, nonces or salts in a running game.
    /// </summary>
    public sealed class DeterministicRandom : IRandomSource
    {
        private readonly byte[] seed;
        private long counter;

        public DeterministicRandom(string seed) : this(Encoding.UTF8.GetBytes(seed ?? ""))
        {
        }

        public DeterministicRandom(byte[] seed)
        {
            this.seed = (byte[])(seed ?? new byte[0]).Clone();
        }

        public void GetBytes(byte[] buffer)
        {
            if (buffer == null)
                throw new ArgumentNullException(nameof(buffer));
            int offset = 0;
            using (SHA256 sha = SHA256.Create())
            {
                while (offset < buffer.Length)
                {
                    byte[] input = new byte[seed.Length + 8];
                    Buffer.BlockCopy(seed, 0, input, 0, seed.Length);
                    long c = counter++;
                    for (int i = 0; i < 8; i++)
                        input[seed.Length + i] = (byte)(c >> (8 * i));
                    byte[] block = sha.ComputeHash(input);
                    int n = Math.Min(block.Length, buffer.Length - offset);
                    Buffer.BlockCopy(block, 0, buffer, offset, n);
                    offset += n;
                }
            }
        }
    }
}
