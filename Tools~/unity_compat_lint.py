#!/usr/bin/env python3
"""Flags APIs that compile against netstandard2.1 but are NOT safe in Unity (Mono / IL2CPP, .NET Standard 2.1 profile).

    python3 Tools~/unity_compat_lint.py [files or folders ...]   (default: every new/changed .cs file under the repo per git status)

Run it before you copy new code into a Unity project: a test or a runtime file that calls an API Unity's runtime does not have compiles in a plain .NET project and
then breaks in the Editor. A line may opt out with the comment  // lint-ok: <reason>.  Code inside an `#if NET5_0_OR_GREATER` (or NETCOREAPP...) branch is skipped:
Unity never compiles it."""
import os, re, subprocess, sys
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))  # the repository root: this file lives in Tools~/
BANNED = [
    (r'\bAesGcm\b', 'AesGcm throws PlatformNotSupported on Unity Mono: use AES-CBC + HMAC (encrypt-then-MAC)'),
    (r'\bChaCha20Poly1305\b', 'not available in Unity: avoid'),
    (r'\bECDiffieHellman', 'ECDH is not reliable across Unity platforms: use the managed X25519 in GameNet.Security'),
    (r'\bECDsa\b', 'ECDsa is not reliable across Unity platforms'),
    (r'\bRandomNumberGenerator\.(GetBytes|Fill|GetInt32)\(', 'static RandomNumberGenerator helpers are .NET Core 3+/5+: use RandomNumberGenerator.Create().GetBytes(byte[])'),
    (r'\bConvert\.(ToHexString|FromHexString)\b', '.NET 5+: write a hex helper'),
    (r'\bSystem\.Text\.Json\b', 'not in Unity: use JsonUtility or hand-written codecs'),
    (r'\bNewtonsoft\b', 'not guaranteed in the project: avoid'),
    (r'\bArgumentNullException\.ThrowIfNull\b|\bArgumentException\.ThrowIf', '.NET 6+'),
    (r'\bRandom\.Shared\b', '.NET 6+'),
    (r'\bStream\.ReadExactly\b|\.ReadExactly\(', '.NET 7+: loop over Read'),
    (r'\.WaitAsync\(', '.NET 6+'),
    (r'\bPeriodicTimer\b', '.NET 6+'),
    (r'\bFile\.SetUnixFileMode\b|\bUnixFileMode\b', '.NET 7+'),
    (r'\bEnvironment\.ProcessId\b', '.NET 5+: Process.GetCurrentProcess().Id'),
    (r'\bGC\.(GetTotalAllocatedBytes|GetGCMemoryInfo|GetAllocatedBytesForCurrentThread)\b', 'not in netstandard2.1 / Unity'),
    (r'\bUnsafe\.(As|Add|Read|Write|SizeOf)\b', 'System.Runtime.CompilerServices.Unsafe is not part of netstandard2.1'),
    (r'\bdynamic\b\s+\w+\s*[=;)]', 'dynamic does not work under IL2CPP'),
    (r'\bSystem\.Reflection\.Emit\b|\.Compile\(\)', 'runtime code generation does not work under IL2CPP'),
    (r'\bCryptographicOperations\b', 'may be missing at runtime on Unity: use ConstantTime.Equals from GameNet.Security'),
    (r'\bRfc2898DeriveBytes\.Pbkdf2\b', '.NET 6+ static: use new Rfc2898DeriveBytes(password, salt, iterations, HashAlgorithmName.SHA256)'),
    (r'\bProcess\.Kill\(\s*true\s*\)', 'Kill(bool) is not in netstandard2.1: use Kill()'),
    (r'\bHashCode\.Combine\b', 'avoid: write the hash by hand'),
    (r'^\s*(?:unsafe\b|fixed\s*\()|\bunsafe\s+(?:class|struct|static|void|\{)', 'unsafe code needs a project setting: avoid'),
    (r'Task[^;]*\.Result\b|\.GetAwaiter\(\)\.GetResult\(\)', 'blocking on a Task result deadlocks UnitySynchronizationContext on the main thread: avoid'),
    (r'\[ModuleInitializer\]', 'not supported by Unity'),
    (r'\bThread\.(Abort|Interrupt)\(', 'Thread.Abort/Interrupt are not supported (IL2CPP) and unsafe: use cooperative stop'),
    (r'\bGC\.Collect\(', 'forcing a GC stalls the frame'),
    (r'\bTask\.(FromCanceled|Run)\(.*CancellationToken', 'fine in Unity but check thread affinity'),  # advisory only
]
ADVISORY = {'fine in Unity but check thread affinity'}
def files():
    args = sys.argv[1:]
    out = []
    if not args:
        st = subprocess.run(['git', 'status', '--porcelain', '-uall'], cwd=ROOT, capture_output=True, text=True).stdout.splitlines()
        args = [l[3:] for l in st if l[3:].endswith('.cs')]
        args = [os.path.join(ROOT, a) for a in args]
    for a in args:
        p = a if os.path.isabs(a) else os.path.join(ROOT, a)
        if os.path.isdir(p):
            for d, _, fs in os.walk(p):
                out += [os.path.join(d, f) for f in fs if f.endswith('.cs')]
        elif os.path.isfile(p) and p.endswith('.cs'):
            out.append(p)
    return out
bad = 0
for f in files():
    try:
        text = open(f, encoding='utf-8', errors='replace').read()
    except OSError:
        continue
    stack = []  # one entry per open #if: True while inside a branch that only exists on .NET 5+/NETCOREAPP (never compiled by Unity)
    for i, line in enumerate(text.splitlines(), 1):
        t = line.strip()
        if t.startswith('#if'):
            stack.append(bool(re.match(r'#if\s+\(?\s*(NET\d|NETCOREAPP|NET5_0_OR_GREATER|NET6_0_OR_GREATER|NET7_0_OR_GREATER|NET8_0_OR_GREATER)', t)) and '!' not in t)
            continue
        if t.startswith('#elif') or t.startswith('#else'):
            if stack:
                stack[-1] = False
            continue
        if t.startswith('#endif'):
            if stack:
                stack.pop()
            continue
        if any(stack):
            continue
        if 'lint-ok' in line:
            continue
        code = line.split('//')[0]
        for pat, why in BANNED:
            if re.search(pat, code):
                if why in ADVISORY:
                    continue
                if why.startswith('forcing a GC') and '/Tests/' in f.replace('\\', '/'):
                    continue  # a test may force a collection to measure allocations; it never runs in a frame
                print(f"{os.path.relpath(f, ROOT)}:{i}: {why}\n    {line.strip()[:140]}")
                bad += 1
print(f"-- {bad} Unity-compat finding(s) --")
sys.exit(1 if bad else 0)
