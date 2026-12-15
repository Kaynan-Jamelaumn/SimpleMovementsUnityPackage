using System;
using System.Security.Cryptography;
using System.Text;

namespace GameNet.Security
{
    /// <summary>Constants of the secure channel (wire format version 2).</summary>
    public static class SecureChannelProtocol
    {
        /// <summary>The suite: Noise "NK" pattern, X25519, AES-256-CBC + HMAC-SHA256 (encrypt-then-MAC), SHA-256.</summary>
        public const string Name = "SMS1_NK_25519_AES256CBC-HMACSHA256_SHA256";

        /// <summary>
        /// The protocol version. Version 2 moved it into the CLEAR, right after the type byte of the hello (see <see cref="HelloSize"/>), so a server drops a hello of another version BEFORE any
        /// elliptic-curve work and can tell the client to update the game; the same number is also carried inside the encrypted payload and in the handshake hash (the header is authenticated).
        /// </summary>
        public const ushort Version = 2;

        /// <summary>The version as it appears in the cleartext hello header.</summary>
        public const byte VersionByte = (byte)Version;

        /// <summary>Frame types (first byte of every message).</summary>
        public const byte TypeKeyQuery = 0x00;
        public const byte TypeHello = 0x01;
        public const byte TypeReply = 0x02;
        public const byte TypeData = 0x03;
        /// <summary>The server's answer to a hello it cannot use (wrong key, damaged): one byte, nothing else is revealed.</summary>
        public const byte TypeReject = 0x04;
        /// <summary>The server's answer to a first hello: this byte and a <see cref="CookieSize"/>-byte retry cookie. The client sends its hello again inside a <see cref="TypeCookieHello"/>.</summary>
        public const byte TypeCookie = 0x05;
        /// <summary><c>TypeCookieHello | cookie(16) | hello</c>: a hello that proves its sender can receive at its address. Only this reaches the elliptic-curve work.</summary>
        public const byte TypeCookieHello = 0x06;
        /// <summary>The server's answer to a hello of another protocol version: one byte. The client must be updated (it does not try another key).</summary>
        public const byte TypeOutdated = 0x07;
        /// <summary>The server's answer to a hello it has no budget for right now: one byte. The client may try again ONCE after a few seconds.</summary>
        public const byte TypeBusy = 0x08;

        public const int KeySize = 32;
        public const int TagSize = 32;
        public const int BlockSize = 16;
        /// <summary>Bytes of a retry cookie.</summary>
        public const int CookieSize = 16;
        /// <summary>
        /// Largest plaintext of one data frame: 8 KiB. The network library (Fish-Net) accepts at most 20,480 bytes in a packet from a client, and a frame must stay under HALF of that, so that the packet that carries
        /// it (the frame and its RPC envelope) is never the reason a connection is cut: <c>2 * (MaxPlaintext + DataFrameOverhead)</c> is 16,498, under 20,480. Everything a client says to the account service
        /// (a login, a character) is a few hundred bytes to about 4 KiB; the server's biggest message is the character list, which the codec cuts to fit.
        /// </summary>
        public const int MaxPlaintext = 8 * 1024;
        /// <summary>Bytes of a key id (the start of SHA-256 of a server public key): lets a server drop a hello for a key it does not hold WITHOUT any elliptic-curve work.</summary>
        public const int KeyIdSize = 4;
        /// <summary>The cleartext header of a hello after its type byte: the protocol version (1 byte) and the key id.</summary>
        public const int HelloHeaderSize = 1 + KeyIdSize;
        /// <summary>The hello: type, version, key id, ephemeral key, the encrypted version (one block) and its tag. Exactly this long, or it is refused before any work.</summary>
        public const int HelloSize = 1 + HelloHeaderSize + 32 + BlockSize + TagSize;
        /// <summary>A hello that carries its retry cookie: type, cookie, hello. Exactly this long.</summary>
        public const int CookieHelloSize = 1 + CookieSize + HelloSize;
        /// <summary>The cookie reply: type and cookie. Always SHORTER than the hello that asked for it, so a spoofed source gains nothing by making the server answer it.</summary>
        public const int CookieReplySize = 1 + CookieSize;
        /// <summary>The reply: type, ephemeral key, the encrypted version (one block) and its tag.</summary>
        public const int ReplySize = 1 + 32 + BlockSize + TagSize;
        /// <summary>
        /// A key query (trust on first use: "which key do you have?"). It is PADDED to the size of the largest answer (a type byte, a count and four keys) because a server must never send an unproven
        /// peer more than that peer sent: a one-byte query answered with 130 bytes would let a spoofed source aim the server at a victim.
        /// </summary>
        public const int KeyQuerySize = 2 + 4 * 32;

        /// <summary>The id of a public key as carried in a hello.</summary>
        public static byte[] KeyId(byte[] publicKey)
        {
            byte[] hash;
            using (SHA256 sha = SHA256.Create())
                hash = sha.ComputeHash(publicKey);
            var id = new byte[KeyIdSize];
            Buffer.BlockCopy(hash, 0, id, 0, KeyIdSize);
            return id;
        }

        /// <summary>The padded key query a client sends.</summary>
        public static byte[] BuildKeyQuery()
        {
            var q = new byte[KeyQuerySize];
            q[0] = TypeKeyQuery;
            return q;
        }

        /// <summary><c>TypeCookie | cookie</c>.</summary>
        public static byte[] BuildCookieReply(byte[] cookie)
        {
            if (cookie == null || cookie.Length != CookieSize)
                throw new ArgumentException("A cookie is " + CookieSize + " bytes.", nameof(cookie));
            var f = new byte[CookieReplySize];
            f[0] = TypeCookie;
            Buffer.BlockCopy(cookie, 0, f, 1, CookieSize);
            return f;
        }

        /// <summary><c>TypeCookieHello | cookie | hello</c>.</summary>
        public static byte[] BuildCookieHello(byte[] cookie, byte[] hello)
        {
            if (cookie == null || cookie.Length != CookieSize)
                throw new ArgumentException("A cookie is " + CookieSize + " bytes.", nameof(cookie));
            if (hello == null || hello.Length != HelloSize)
                throw new ArgumentException("A hello is " + HelloSize + " bytes.", nameof(hello));
            var f = new byte[CookieHelloSize];
            f[0] = TypeCookieHello;
            Buffer.BlockCopy(cookie, 0, f, 1, CookieSize);
            Buffer.BlockCopy(hello, 0, f, 1 + CookieSize, HelloSize);
            return f;
        }

        /// <summary>After this many frames in one direction the session closes (a new handshake makes new keys).</summary>
        public const ulong MaxFrames = 1UL << 40;

        public const int DataFrameOverhead = 1 + 8 + TagSize + BlockSize; // type, counter, tag, worst-case padding
    }

    /// <summary>A record cipher: seals and opens messages under a key, with a counter that must never repeat and associated data. The secure channel uses <see cref="SecureCipher"/>; tests plug in the official Noise ciphers to check the handshake logic against an independent implementation.</summary>
    public interface IRecordCipher : IDisposable
    {
        byte[] Seal(ulong counter, byte[] associatedData, byte[] plaintext);
        bool TryOpen(ulong counter, byte[] associatedData, byte[] data, int offset, int length, out byte[] plaintext);
    }

    public delegate IRecordCipher RecordCipherFactory(byte[] key);

    /// <summary>
    /// The record layer: AES-256-CBC with an IV that is the encryption of the message counter (unique per message, nothing to send), then HMAC-SHA256
    /// over counter, associated data and ciphertext (encrypt-then-MAC: the MAC is checked, in constant time, BEFORE anything is decrypted).
    /// Three independent keys are derived from the 32-byte key with domain-separated HMACs.
    /// </summary>
    public sealed class SecureCipher : IRecordCipher
    {
        private static readonly byte[] LabelEnc = Encoding.ASCII.GetBytes("SMS1 enc");
        private static readonly byte[] LabelMac = Encoding.ASCII.GetBytes("SMS1 mac");
        private static readonly byte[] LabelIv = Encoding.ASCII.GetBytes("SMS1 iv");

        private readonly byte[] encKey;
        private readonly byte[] macKey;
        private readonly byte[] ivKey;
        private readonly Aes cbc;
        private readonly Aes ecb;
        private readonly object gate = new object();

        public SecureCipher(byte[] key)
        {
            if (key == null || key.Length != SecureChannelProtocol.KeySize)
                throw new ArgumentException("A cipher key is 32 bytes.", nameof(key));
            encKey = Hkdf.Hmac(key, LabelEnc);
            macKey = Hkdf.Hmac(key, LabelMac);
            ivKey = Hkdf.Hmac(key, LabelIv);
            cbc = Aes.Create();
            cbc.Mode = CipherMode.CBC;
            cbc.Padding = PaddingMode.PKCS7;
            cbc.Key = encKey;
            ecb = Aes.Create();
            ecb.Mode = CipherMode.ECB;
            ecb.Padding = PaddingMode.None;
            ecb.Key = ivKey;
        }

        private byte[] Iv(ulong counter)
        {
            var block = new byte[16];
            for (int i = 0; i < 8; i++)
                block[15 - i] = (byte)(counter >> (8 * i));
            using (ICryptoTransform t = ecb.CreateEncryptor())
                return t.TransformFinalBlock(block, 0, 16);
        }

        private byte[] Mac(ulong counter, byte[] ad, byte[] ciphertext, int offset, int count)
        {
            byte[] a = ad ?? new byte[0];
            var data = new byte[8 + 4 + a.Length + count];
            for (int i = 0; i < 8; i++)
                data[7 - i] = (byte)(counter >> (8 * i));
            data[8] = (byte)(a.Length >> 24);
            data[9] = (byte)(a.Length >> 16);
            data[10] = (byte)(a.Length >> 8);
            data[11] = (byte)a.Length;
            Buffer.BlockCopy(a, 0, data, 12, a.Length);
            Buffer.BlockCopy(ciphertext, offset, data, 12 + a.Length, count);
            using (var h = new HMACSHA256(macKey))
                return h.ComputeHash(data);
        }

        /// <summary>Ciphertext followed by the 32-byte tag.</summary>
        public byte[] Seal(ulong counter, byte[] ad, byte[] plaintext)
        {
            lock (gate)
            {
                byte[] iv = Iv(counter);
                byte[] ct;
                using (ICryptoTransform t = cbc.CreateEncryptor(encKey, iv))
                    ct = t.TransformFinalBlock(plaintext ?? new byte[0], 0, plaintext != null ? plaintext.Length : 0);
                byte[] tag = Mac(counter, ad, ct, 0, ct.Length);
                var result = new byte[ct.Length + tag.Length];
                Buffer.BlockCopy(ct, 0, result, 0, ct.Length);
                Buffer.BlockCopy(tag, 0, result, ct.Length, tag.Length);
                return result;
            }
        }

        /// <summary>Checks the tag over <c>data[offset..offset+length)</c> (ciphertext then tag) and decrypts. False for anything wrong.</summary>
        public bool TryOpen(ulong counter, byte[] ad, byte[] data, int offset, int length, out byte[] plaintext)
        {
            plaintext = null;
            int ctLength = length - SecureChannelProtocol.TagSize;
            if (data == null || offset < 0 || length < 0 || offset + length > data.Length || ctLength < SecureChannelProtocol.BlockSize || ctLength % SecureChannelProtocol.BlockSize != 0)
                return false;
            lock (gate)
            {
                byte[] expected = Mac(counter, ad, data, offset, ctLength);
                var tag = new byte[SecureChannelProtocol.TagSize];
                Buffer.BlockCopy(data, offset + ctLength, tag, 0, tag.Length);
                if (!ConstantTime.AreEqual(expected, tag))
                    return false;
                try
                {
                    byte[] iv = Iv(counter);
                    using (ICryptoTransform t = cbc.CreateDecryptor(encKey, iv))
                        plaintext = t.TransformFinalBlock(data, offset, ctLength);
                    return true;
                }
                catch (CryptographicException)
                {
                    plaintext = null;
                    return false;
                }
            }
        }

        public void Dispose()
        {
            Array.Clear(encKey, 0, encKey.Length);
            Array.Clear(macKey, 0, macKey.Length);
            Array.Clear(ivKey, 0, ivKey.Length);
            cbc.Dispose();
            ecb.Dispose();
        }
    }

    /// <summary>The Noise symmetric state (chaining key, handshake hash, current cipher key and its message counter), over any <see cref="IRecordCipher"/>.</summary>
    public sealed class SymmetricState : IDisposable
    {
        private byte[] ck;
        private byte[] h;
        private readonly RecordCipherFactory factory;
        private IRecordCipher cipher;
        private ulong n;

        public SymmetricState(string protocolName, RecordCipherFactory factory = null)
        {
            this.factory = factory ?? (key => new SecureCipher(key));
            byte[] name = Encoding.ASCII.GetBytes(protocolName);
            using (SHA256 sha = SHA256.Create())
                h = name.Length <= 32 ? Pad(name) : sha.ComputeHash(name);
            ck = (byte[])h.Clone();
        }

        private static byte[] Pad(byte[] name)
        {
            var b = new byte[32];
            Buffer.BlockCopy(name, 0, b, 0, name.Length);
            return b;
        }

        public byte[] Hash => (byte[])h.Clone();

        public void MixHash(byte[] data)
        {
            byte[] d = data ?? new byte[0];
            var input = new byte[h.Length + d.Length];
            Buffer.BlockCopy(h, 0, input, 0, h.Length);
            Buffer.BlockCopy(d, 0, input, h.Length, d.Length);
            using (SHA256 sha = SHA256.Create())
                h = sha.ComputeHash(input);
        }

        /// <summary>Noise HKDF with two outputs: temp = HMAC(ck, ikm); out1 = HMAC(temp, 0x01); out2 = HMAC(temp, out1 || 0x02).</summary>
        public static void Hkdf2(byte[] chainingKey, byte[] ikm, out byte[] out1, out byte[] out2)
        {
            byte[] temp = Hkdf.Hmac(chainingKey, ikm ?? new byte[0]);
            out1 = Hkdf.Hmac(temp, new byte[] { 0x01 });
            out2 = Hkdf.Hmac(temp, out1, new byte[] { 0x02 });
            Array.Clear(temp, 0, temp.Length);
        }

        public void MixKey(byte[] ikm)
        {
            Hkdf2(ck, ikm, out byte[] newCk, out byte[] k);
            Array.Clear(ck, 0, ck.Length);
            ck = newCk;
            cipher?.Dispose();
            cipher = factory(k);
            Array.Clear(k, 0, k.Length);
            n = 0;
        }

        public byte[] EncryptAndHash(byte[] plaintext)
        {
            byte[] ct = cipher == null ? (plaintext ?? new byte[0]) : cipher.Seal(n++, h, plaintext);
            MixHash(ct);
            return ct;
        }

        public bool DecryptAndHash(byte[] data, int offset, int length, out byte[] plaintext)
        {
            plaintext = null;
            if (cipher == null)
            {
                var copy = new byte[length];
                Buffer.BlockCopy(data, offset, copy, 0, length);
                plaintext = copy;
            }
            else if (!cipher.TryOpen(n, h, data, offset, length, out plaintext))
                return false;
            n++;
            var ct = new byte[length];
            Buffer.BlockCopy(data, offset, ct, 0, length);
            MixHash(ct);
            return true;
        }

        public void Split(out byte[] k1, out byte[] k2) => Hkdf2(ck, new byte[0], out k1, out k2);

        /// <summary>
        /// A SECRET shared by both ends of the finished handshake (derived from the chaining key; the handshake hash, by contrast, is public: it is computed from what crosses
        /// the wire). Feeds <see cref="SecureSession.ExportKey"/>.
        /// </summary>
        public byte[] ExportSecret() => Hkdf.Expand(ck, Encoding.ASCII.GetBytes("SMS1 export"), 32);

        public void Dispose()
        {
            Array.Clear(ck, 0, ck.Length);
            cipher?.Dispose();
        }
    }

    /// <summary>
    /// An established secure channel: one direction's keys each way. Frames are <c>0x03 | counter(8, big endian) | ciphertext | tag(32)</c>. The carrier is
    /// reliable and ordered, so the receiver demands EXACTLY the next counter: a repeated, skipped or reordered frame is an attack or a bug and closes the
    /// session. Any frame that fails to open also closes it (no resynchronisation, no oracle). Associated data (<c>ad</c>) is authenticated, not sent.
    /// <para><b>Ordering is part of the contract.</b> The counter is taken when a frame is sealed, so frames must be SENT in the order they were sealed: use
    /// <see cref="SealAndSend"/>, which seals and hands the frame to the sender under one lock. (Sealing on one thread and sending from another can reorder frames
    /// and the receiver will then, correctly, close the session.)</para>
    /// </summary>
    public sealed class SecureSession : IDisposable
    {
        private readonly SecureCipher sendCipher;
        private readonly SecureCipher recvCipher;
        private readonly byte[] exportSecret;
        private readonly object gate = new object();
        private ulong sendCounter;
        private ulong recvCounter;

        /// <summary>The final handshake hash: both sides hold the same value and nobody else can change it, but it is NOT secret (it is computed from what crossed the wire). Bind proofs (node secrets) to it; never use it as a key.</summary>
        public byte[] ChannelBinding { get; }

        public bool IsInitiator { get; }
        public bool IsClosed { get; private set; }
        public ulong SentFrames => sendCounter;
        public ulong ReceivedFrames => recvCounter;

        internal SecureSession(byte[] sendKey, byte[] receiveKey, byte[] binding, byte[] exportSecret, bool initiator)
        {
            sendCipher = new SecureCipher(sendKey);
            recvCipher = new SecureCipher(receiveKey);
            ChannelBinding = binding;
            this.exportSecret = exportSecret;
            IsInitiator = initiator;
        }

        /// <summary>
        /// Key material both ends can derive and nobody else can (for binding another layer to this channel, for instance a game transport's keys to the login that
        /// opened the session). Different labels give independent keys.
        /// </summary>
        public byte[] ExportKey(string label, int length)
        {
            if (string.IsNullOrEmpty(label))
                throw new ArgumentException("A label is required.", nameof(label));
            return Hkdf.Expand(Hkdf.Extract(null, exportSecret), Encoding.UTF8.GetBytes("SMS1 key|" + label), length);
        }

        /// <summary>The frame for <paramref name="plaintext"/> (at most <see cref="SecureChannelProtocol.MaxPlaintext"/> bytes). The caller must send frames in the order of the calls: prefer <see cref="SealAndSend"/>.</summary>
        public byte[] Seal(byte[] plaintext, byte[] ad = null)
        {
            lock (gate)
                return SealLocked(plaintext, ad);
        }

        /// <summary>Seals and passes the frame to <paramref name="send"/> while holding the session's lock, so frames leave in exactly the order their counters were taken, whatever threads call.</summary>
        public void SealAndSend(byte[] plaintext, byte[] ad, Action<byte[]> send)
        {
            if (send == null)
                throw new ArgumentNullException(nameof(send));
            lock (gate)
                send(SealLocked(plaintext, ad));
        }

        private byte[] SealLocked(byte[] plaintext, byte[] ad)
        {
            if (plaintext != null && plaintext.Length > SecureChannelProtocol.MaxPlaintext)
                throw new ArgumentException("The message is too large for one frame.", nameof(plaintext));
            if (IsClosed)
                throw new InvalidOperationException("The secure session is closed.");
            if (sendCounter >= SecureChannelProtocol.MaxFrames)
            {
                IsClosed = true;
                throw new InvalidOperationException("The secure session is exhausted: connect again.");
            }
            ulong n = sendCounter++;
            byte[] body = sendCipher.Seal(n, DataAd(ad), plaintext);
            var frame = new byte[1 + 8 + body.Length];
            frame[0] = SecureChannelProtocol.TypeData;
            for (int i = 0; i < 8; i++)
                frame[8 - i] = (byte)(n >> (8 * i));
            Buffer.BlockCopy(body, 0, frame, 9, body.Length);
            return frame;
        }

        /// <summary>Opens the next frame. False (and the session is CLOSED) when it is malformed, altered, replayed, reordered or from the wrong direction. Frames must be passed in the order they arrived.</summary>
        public bool TryOpen(byte[] frame, byte[] ad, out byte[] plaintext)
        {
            plaintext = null;
            lock (gate)
            {
                if (IsClosed)
                    return false;
                if (frame == null || frame.Length < 1 + 8 + SecureChannelProtocol.TagSize + SecureChannelProtocol.BlockSize
                    || frame.Length > SecureChannelProtocol.MaxPlaintext + SecureChannelProtocol.DataFrameOverhead || frame[0] != SecureChannelProtocol.TypeData)
                {
                    IsClosed = true;
                    return false;
                }
                ulong n = 0;
                for (int i = 0; i < 8; i++)
                    n = (n << 8) | frame[1 + i];
                if (n != recvCounter || !recvCipher.TryOpen(n, DataAd(ad), frame, 9, frame.Length - 9, out plaintext))
                {
                    plaintext = null;
                    IsClosed = true;
                    return false;
                }
                recvCounter++;
                return true;
            }
        }

        private static byte[] DataAd(byte[] ad)
        {
            byte[] a = ad ?? new byte[0];
            var full = new byte[1 + a.Length];
            full[0] = SecureChannelProtocol.TypeData;
            Buffer.BlockCopy(a, 0, full, 1, a.Length);
            return full;
        }

        public void Close()
        {
            lock (gate)
                IsClosed = true;
        }

        public void Dispose()
        {
            Close();
            sendCipher.Dispose();
            recvCipher.Dispose();
        }
    }

    /// <summary>
    /// The client's side of the handshake (Noise NK: the client already knows the server's static public key). Use once:
    /// <c>hello = CreateHello()</c>, send it, then <c>TryFinish(reply, ...)</c> with the server's answer.
    /// The server is authenticated by the first message: only the holder of the matching private key can answer. The hello carries NO application data: it is encrypted only
    /// to the server's long-term key (no forward secrecy, and anyone can replay it), so nothing may ever depend on it; the first application message is a data frame.
    /// </summary>
    public sealed class SecureInitiator
    {
        private readonly byte[] serverPublic;
        private readonly byte[] prologue;
        private readonly IRandomSource rng;
        private SymmetricState state;
        private KeyPair ephemeral;
        private bool done;

        public SecureInitiator(byte[] serverPublic, byte[] prologue = null, IRandomSource rng = null)
        {
            if (serverPublic == null || serverPublic.Length != Curve25519.KeySize)
                throw new ArgumentException("A server public key is 32 bytes.", nameof(serverPublic));
            this.serverPublic = (byte[])serverPublic.Clone();
            this.prologue = prologue != null ? (byte[])prologue.Clone() : new byte[0];
            this.rng = rng ?? SystemRandom.Instance;
        }

        public byte[] CreateHello()
        {
            if (state != null)
                throw new InvalidOperationException("The hello was already made.");
            byte[] keyId = SecureChannelProtocol.KeyId(serverPublic);
            // the cleartext header (version, key id) is part of the handshake hash: nobody can alter it without breaking the handshake
            var header = new byte[SecureChannelProtocol.HelloHeaderSize];
            header[0] = SecureChannelProtocol.VersionByte;
            Buffer.BlockCopy(keyId, 0, header, 1, SecureChannelProtocol.KeyIdSize);
            state = new SymmetricState(SecureChannelProtocol.Name);
            state.MixHash(prologue);
            state.MixHash(serverPublic);
            state.MixHash(header);
            ephemeral = Curve25519.GenerateKeyPair(rng);
            state.MixHash(ephemeral.Public);
            if (!Curve25519.TryAgree(ephemeral.Private, serverPublic, out byte[] es))
                throw new ArgumentException("That server public key is not usable.", nameof(serverPublic));
            state.MixKey(es);
            Array.Clear(es, 0, es.Length);
            byte[] ct = state.EncryptAndHash(HandshakePayload.Version());
            var hello = new byte[SecureChannelProtocol.HelloSize];
            hello[0] = SecureChannelProtocol.TypeHello;
            Buffer.BlockCopy(header, 0, hello, 1, header.Length);
            Buffer.BlockCopy(ephemeral.Public, 0, hello, 1 + header.Length, Curve25519.KeySize);
            Buffer.BlockCopy(ct, 0, hello, 1 + header.Length + Curve25519.KeySize, ct.Length);
            return hello;
        }

        /// <summary>Processes the server's reply. False for anything but a genuine answer from the holder of the server's private key.</summary>
        public bool TryFinish(byte[] reply, out SecureSession session)
        {
            session = null;
            if (state == null || done)
                return false;
            done = true;
            if (reply == null || reply.Length != SecureChannelProtocol.ReplySize || reply[0] != SecureChannelProtocol.TypeReply)
                return false;
            var serverEphemeral = new byte[Curve25519.KeySize];
            Buffer.BlockCopy(reply, 1, serverEphemeral, 0, serverEphemeral.Length);
            state.MixHash(serverEphemeral);
            if (!Curve25519.TryAgree(ephemeral.Private, serverEphemeral, out byte[] ee))
                return false;
            state.MixKey(ee);
            Array.Clear(ee, 0, ee.Length);
            if (!state.DecryptAndHash(reply, 1 + Curve25519.KeySize, reply.Length - 1 - Curve25519.KeySize, out byte[] payload) || !HandshakePayload.IsVersion(payload))
                return false;
            state.Split(out byte[] k1, out byte[] k2);
            session = new SecureSession(k1, k2, state.Hash, state.ExportSecret(), true);
            Array.Clear(k1, 0, k1.Length);
            Array.Clear(k2, 0, k2.Length);
            ephemeral.Wipe();
            state.Dispose();
            return true;
        }
    }

    /// <summary>
    /// The server's side of the handshake. It holds one or more static key pairs (the current one and retired ones, so a key can be rotated without
    /// locking out clients that still pin the old public key). The hello names the key it is for (a short key id), so a hello for a key the server does not hold is dropped
    /// BEFORE any elliptic-curve work, and a hello for a held key costs exactly one Diffie-Hellman to refuse, however many keys are held.
    /// </summary>
    public sealed class SecureResponder
    {
        private readonly System.Collections.Generic.IReadOnlyList<KeyPair> keys;
        private readonly byte[][] keyIds;
        private readonly byte[] prologue;
        private readonly IRandomSource rng;

        public SecureResponder(System.Collections.Generic.IReadOnlyList<KeyPair> serverKeys, byte[] prologue = null, IRandomSource rng = null)
        {
            if (serverKeys == null || serverKeys.Count == 0)
                throw new ArgumentException("A responder needs at least one static key.", nameof(serverKeys));
            keys = serverKeys;
            keyIds = new byte[serverKeys.Count][];
            for (int i = 0; i < serverKeys.Count; i++)
                keyIds[i] = SecureChannelProtocol.KeyId(serverKeys[i].Public);
            this.prologue = prologue != null ? (byte[])prologue.Clone() : new byte[0];
            this.rng = rng ?? SystemRandom.Instance;
        }

        /// <summary>
        /// Does the hello that starts at <paramref name="offset"/> of <paramref name="frame"/> (<c>type | version | key id | ...</c>) name a key this server holds? A hello for any other key cannot succeed, and finding
        /// that out costs no elliptic-curve work at all (the key id is public), so a caller can refuse it BEFORE it spends any handshake budget or slot on it. The hello is not otherwise looked at.
        /// </summary>
        public bool HoldsKeyOf(byte[] frame, int offset)
        {
            if (frame == null || offset < 0 || frame.Length - offset < 1 + SecureChannelProtocol.HelloHeaderSize)
                return false;
            for (int i = 0; i < keyIds.Length; i++)
            {
                bool same = true;
                for (int b = 0; b < SecureChannelProtocol.KeyIdSize; b++)
                    if (frame[offset + 2 + b] != keyIds[i][b])
                        same = false; // no early exit: the id is public, but there is no reason to make the comparison depend on where it differs
                if (same)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Processes a hello and makes the reply. False (nothing else is set) for anything that is not a well-formed hello for one of the keys: wrong type or length, a key id
        /// we do not hold, a low-order key, altered bytes, an unknown protocol version.
        /// </summary>
        public bool TryAccept(byte[] hello, out byte[] reply, out SecureSession session)
        {
            reply = null;
            session = null;
            if (hello == null || hello.Length != SecureChannelProtocol.HelloSize || hello[0] != SecureChannelProtocol.TypeHello)
                return false;
            if (hello[1] != SecureChannelProtocol.VersionByte)
                return false; // another protocol version: dropped before any elliptic-curve work (the caller tells the client to update)
            var header = new byte[SecureChannelProtocol.HelloHeaderSize];
            Buffer.BlockCopy(hello, 1, header, 0, header.Length);
            var clientEphemeral = new byte[Curve25519.KeySize];
            Buffer.BlockCopy(hello, 1 + header.Length, clientEphemeral, 0, clientEphemeral.Length);
            var keyId = new byte[SecureChannelProtocol.KeyIdSize];
            Buffer.BlockCopy(hello, 2, keyId, 0, keyId.Length);
            int payloadOffset = 1 + header.Length + Curve25519.KeySize;

            for (int i = 0; i < keys.Count; i++)
            {
                if (!ConstantTime.AreEqual(keyIds[i], keyId))
                    continue;
                KeyPair candidate = keys[i];
                var state = new SymmetricState(SecureChannelProtocol.Name);
                state.MixHash(prologue);
                state.MixHash(candidate.Public);
                state.MixHash(header);
                state.MixHash(clientEphemeral);
                if (!Curve25519.TryAgree(candidate.Private, clientEphemeral, out byte[] es))
                {
                    state.Dispose();
                    return false; // a low-order ephemeral key: no key of ours can help
                }
                state.MixKey(es);
                Array.Clear(es, 0, es.Length);
                if (!state.DecryptAndHash(hello, payloadOffset, hello.Length - payloadOffset, out byte[] payload) || !HandshakePayload.IsVersion(payload))
                {
                    state.Dispose();
                    continue; // another key may share the id (a collision is possible, if unlikely)
                }
                KeyPair e = Curve25519.GenerateKeyPair(rng);
                state.MixHash(e.Public);
                if (!Curve25519.TryAgree(e.Private, clientEphemeral, out byte[] ee))
                {
                    state.Dispose();
                    return false;
                }
                state.MixKey(ee);
                Array.Clear(ee, 0, ee.Length);
                byte[] ct = state.EncryptAndHash(HandshakePayload.Version());
                state.Split(out byte[] k1, out byte[] k2);
                session = new SecureSession(k2, k1, state.Hash, state.ExportSecret(), false);
                Array.Clear(k1, 0, k1.Length);
                Array.Clear(k2, 0, k2.Length);
                reply = new byte[SecureChannelProtocol.ReplySize];
                reply[0] = SecureChannelProtocol.TypeReply;
                Buffer.BlockCopy(e.Public, 0, reply, 1, Curve25519.KeySize);
                Buffer.BlockCopy(ct, 0, reply, 1 + Curve25519.KeySize, ct.Length);
                e.Wipe();
                state.Dispose();
                return true;
            }
            return false;
        }
    }

    internal static class HandshakePayload
    {
        /// <summary>The whole payload of a hello and of a reply: the protocol version. (No nonces, no application data: see <see cref="SecureInitiator"/>.)</summary>
        internal static byte[] Version() => new[] { (byte)(SecureChannelProtocol.Version >> 8), (byte)SecureChannelProtocol.Version };

        internal static bool IsVersion(byte[] payload) =>
            payload != null && payload.Length == 2 && ((payload[0] << 8) | payload[1]) == SecureChannelProtocol.Version;
    }
}
