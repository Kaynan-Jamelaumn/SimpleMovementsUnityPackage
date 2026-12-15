#!/usr/bin/env python3
"""
Checks that every client-callable server handler passes the shared guard (NetRpcGuard) before it does anything.

    python3 Tools~/rpc_lint.py [folder-or-file ...]        (default: the folder this script lives next to)
    python3 Tools~/rpc_lint.py --corpus [file]             (run the shared probe corpus; default Tools~/rpc_lint_corpus.txt)

A handler is any method marked [ServerRpc ...] (in any spelling: [FishNet.Object.ServerRpc(...)], [Preserve, ServerRpc], [ServerRpcAttribute]). It must START (after comments and blank lines) with

        if (!NetRpcGuard.Enter(conn, SomeRpcId[, payloadBytes])) return;        (or NetRpcGuard.Enter(this, conn, ...) for an owner-only call)

so a stranger, a flood or an oversized payload is refused BEFORE any parsing, allocation or game logic. The statement must really leave the handler when the gate says no (a bare "return;" or a
block with one), and SomeRpcId must be a field defined with NetRpcGuard.Define (in the same file or another file of the same folder: the other half of a partial class). A handler that answers to anybody
(RequireOwnership = false) must identify the caller with its own  NetworkConnection conn = null  parameter, never `this` (that would charge, and log in, the object's OWNER).
A handler that must stay open on purpose carries the comment   // rpc-guard-ok: <reason>   on one of the two lines above its [ServerRpc] attribute.

The other two ways a client can reach the server without an RPC are not gated by NetRpcGuard: Fish-Net's prediction input [Replicate] and RegisterBroadcast. Each one must carry the same
// rpc-guard-ok: <what bounds it>   comment, so that it stays a conscious decision.

It also reports, inside files that have handlers:
  * a table that clears itself when it grows       (if (x.Count > N) x.Clear();)   - one attacker can trigger it on purpose and reset everybody's limits
  * a limiter that reads Time.unscaledTime / Time.time as a float                   - use the guard (long milliseconds from a monotonic clock)
Exit status 1 when anything is found (so a build or CI job can stop).

The same rules live in Networking/Core/Security/RpcSourceScanner.cs (the unit test and the editor's build check). Both are held to ONE list of cases, Tools~/rpc_lint_corpus.txt:
`rpc_lint.py --corpus` runs it here and SecurityRpcScannerTests runs it there, so the two cannot drift apart.
"""
import os
import re
import sys

ATTR = re.compile(r'\[[^\]]*?\bServerRpc(?:Attribute)?\b[^\]]*\]')
REPLICATE = re.compile(r'\[[^\]]*?\bReplicate(?:Attribute)?\b[^\]]*\]')
BROADCAST = re.compile(r'\bRegisterBroadcast\b')
FIRST = re.compile(r'\s*if\s*\(\s*!\s*NetRpcGuard\s*\.\s*Enter\s*\(')
RETURN_WORD = re.compile(r'\breturn\b')
IDENT = re.compile(r'[A-Za-z_]\w*')
DEFINITION = re.compile(r'\bRpcId\s+(\w+)\s*=\s*NetRpcGuard\s*\.\s*Define\s*\(')
NO_OWNERSHIP = re.compile(r'RequireOwnership\s*=\s*false')
SELF_CLEARING = re.compile(r'\.Count\s*(?:>=|>)\s*\d{2,}\s*\)\s*\{?\s*[A-Za-z_][\w\.]*\.Clear\s*\(\s*\)')
SELF_CLEARING2 = re.compile(r'\.Count\s*(?:>=|>)\s*\d{2,}[^;{]*\)\s*\n?\s*\{?\s*\n?\s*[A-Za-z_][\w\.]*\.Clear\s*\(\s*\)')
FLOAT_TIME = re.compile(r'\bTime\.(?:unscaledTime|time|realtimeSinceStartup)\b')


def strip_comments_keep_lines(text):
    """Blank out // and /* */ comments and the contents of strings and char literals (keeps line numbers and offsets). Mirrors RpcSourceScanner.StripCommentsAndStrings."""
    out = []
    i, n = 0, len(text)
    while i < n:
        c = text[i]
        if c == '/' and i + 1 < n and text[i + 1] == '/':
            j = i
            while j < n and text[j] != '\n':
                j += 1
            out.append(' ' * (j - i))
            i = j
        elif c == '/' and i + 1 < n and text[i + 1] == '*':
            out.append('  ')
            i += 2
            while i < n and not (text[i] == '*' and i + 1 < n and text[i + 1] == '/'):
                out.append('\n' if text[i] == '\n' else ' ')
                i += 1
            if i < n:
                out.append('  ')
                i += 2
        elif c == '@' and i + 1 < n and text[i + 1] == '"':
            # verbatim string: no escapes, "" is a quote
            out.append('@"')
            i += 2
            while i < n:
                if text[i] == '"' and i + 1 < n and text[i + 1] == '"':
                    out.append('  ')
                    i += 2
                elif text[i] == '"':
                    break
                else:
                    out.append('\n' if text[i] == '\n' else ' ')
                    i += 1
            if i < n:
                out.append('"')
                i += 1
        elif c == '"' or c == "'":
            # a string or a char literal ('"' must not open a string); neither runs past the end of its line
            quote = c
            out.append(quote)
            i += 1
            while i < n and text[i] != quote and text[i] != '\n':
                if text[i] == '\\' and i + 1 < n:
                    out.append('  ')
                    i += 2
                else:
                    out.append(' ')
                    i += 1
            if i < n and text[i] == quote:
                out.append(quote)
                i += 1
        else:
            out.append(c)
            i += 1
    return ''.join(out)


def line_of(text, pos):
    return text.count('\n', 0, pos) + 1


def exempt(raw_lines, line):
    """The comment that exempts an entry point: on its own line or one of the two above it."""
    return 'rpc-guard-ok' in ' '.join(raw_lines[max(0, line - 3):line])


def defined_rpc_ids(raw):
    return set(m.group(1) for m in DEFINITION.finditer(strip_comments_keep_lines(raw)))


def matching(code, start, open_ch, close_ch):
    """Index of the closing character that matches an opening one just before `start` (depth 1), or -1."""
    depth = 1
    for i in range(start, len(code)):
        if code[i] == open_ch:
            depth += 1
        elif code[i] == close_ch:
            depth -= 1
            if depth == 0:
                return i
    return -1


def split_arguments(text):
    args, depth, last = [], 0, 0
    for i, ch in enumerate(text):
        if ch in '([{':
            depth += 1
        elif ch in ')]}':
            depth -= 1
        elif ch == ',' and depth == 0:
            args.append(text[last:i])
            last = i + 1
    args.append(text[last:])
    return args


def check_gate(code, brace, no_ownership, signature, defined):
    """None when the handler body starting at `brace` opens with a real gate; else (line, what is wrong)."""
    start = brace + 1
    while start < len(code) and code[start].isspace():
        start += 1
    first = FIRST.match(code, brace + 1)
    if not first:
        snippet = code[start:].split('\n', 1)[0].strip()[:70]
        return line_of(code, start), 'a [ServerRpc] handler does not start with "if (!NetRpcGuard.Enter(...)) return;" (it starts with: %s)' % snippet
    line = line_of(code, first.end() - 1)
    open_at = first.end()
    close = matching(code, open_at, '(', ')')
    if close < 0:
        return line, 'the gate call "NetRpcGuard.Enter(" is never closed'
    args = split_arguments(code[open_at:close])
    p = close + 1
    while p < len(code) and code[p].isspace():
        p += 1
    if p >= len(code) or code[p] != ')':
        return line, 'the gate must be the whole condition:  if (!NetRpcGuard.Enter(...)) return;'
    p += 1
    while p < len(code) and code[p].isspace():
        p += 1
    if not leaves_the_handler(code, p):
        return line, 'the handler goes on when the gate says no: the statement after if (!NetRpcGuard.Enter(...)) must be  return;'
    if len(args) < 2:
        return line, "NetRpcGuard.Enter needs the caller's connection and the call's RpcId"
    if no_ownership:
        who = args[0].strip()
        if who in ('this', 'null'):
            return line, 'a [ServerRpc(RequireOwnership = false)] handler can be called by anybody: identify the caller with its own  NetworkConnection conn = null  parameter  (NetRpcGuard.Enter(conn, MyRpc)), not with ' + who
        if 'NetworkConnection' not in signature:
            return line, 'a [ServerRpc(RequireOwnership = false)] handler needs a  NetworkConnection conn = null  parameter to know who called'
    if not any(ident.group(0) in defined for a in args[1:] for ident in IDENT.finditer(a)):
        return line, 'NetRpcGuard.Enter must name an RpcId that is defined with NetRpcGuard.Define (a  static readonly RpcId  field of this class); none of the arguments is one'
    return None


def leaves_the_handler(code, p):
    if p >= len(code):
        return False
    if code[p] == '{':
        end = matching(code, p + 1, '{', '}')
        return end >= 0 and bool(RETURN_WORD.search(code[p + 1:end]))
    return bool(re.match(r'return\b', code[p:p + 8]))


def check_source(path, raw, known=None):
    """Findings (path, line, message) of one source text. `known`: RpcId names defined in the other files of the folder."""
    problems = []
    if 'ServerRpc' not in raw and 'Replicate' not in raw and 'RegisterBroadcast' not in raw:
        return problems
    code = strip_comments_keep_lines(raw)
    raw_lines = raw.split('\n')
    defined = set(known or ()) | set(m.group(1) for m in DEFINITION.finditer(code))
    for m in ATTR.finditer(code):
        attr_line = line_of(code, m.start())
        if exempt(raw_lines, attr_line):
            continue
        brace = code.find('{', m.end())
        semi = code.find(';', m.end())
        if brace < 0 or (0 <= semi < brace):
            problems.append((path, attr_line, '[ServerRpc] without a method body'))
            continue
        bad = check_gate(code, brace, bool(NO_OWNERSHIP.search(m.group(0))), code[m.end():brace], defined)
        if bad:
            problems.append((path, bad[0], bad[1]))
    for m in REPLICATE.finditer(code):
        line = line_of(code, m.start())
        if not exempt(raw_lines, line):
            problems.append((path, line, '[Replicate] is a way for a client to reach the server that NetRpcGuard does not gate: say what bounds it with  // rpc-guard-ok: reason  above it'))
    for m in BROADCAST.finditer(code):
        line = line_of(code, m.start())
        if not exempt(raw_lines, line):
            problems.append((path, line, 'RegisterBroadcast is a way for a client to reach the server that NetRpcGuard does not gate: gate it by hand and say so with  // rpc-guard-ok: reason  above it'))
    return problems


_folder_ids = {}


def folder_rpc_ids(directory):
    """The RpcId names defined by any file of this folder (a partial class keeps them in one half and uses them in the other)."""
    if directory not in _folder_ids:
        names = set()
        try:
            for fn in os.listdir(directory):
                if fn.endswith('.cs'):
                    with open(os.path.join(directory, fn), encoding='utf-8', errors='replace') as f:
                        text = f.read()
                    if 'NetRpcGuard' in text:
                        names |= defined_rpc_ids(text)
        except OSError:
            pass
        _folder_ids[directory] = names
    return _folder_ids[directory]


def check_file(path):
    problems = []
    with open(path, encoding='utf-8', errors='replace') as f:
        raw = f.read()
    has_handlers = bool(ATTR.search(raw))
    # A table that wipes itself is dangerous wherever a network call can reach it: the handler files and the services under these folders.
    norm = path.replace('\\', '/')
    reachable = has_handlers or (any(seg in norm for seg in ('/Networking/', '/Housing/', '/HubWorld/')) and '/CustomEditor/' not in norm and '/Tests/' not in norm)
    if not reachable:
        return problems
    code = strip_comments_keep_lines(raw)
    problems += check_source(path, raw, folder_rpc_ids(os.path.dirname(os.path.abspath(path))))
    for m in SELF_CLEARING.finditer(code):
        problems.append((path, line_of(code, m.start()), 'a table clears itself when it grows (an attacker can trigger this to reset everybody\'s limits): use KeyedRateLimiter / RpcGuardCore'))
    for m in SELF_CLEARING2.finditer(code):
        problems.append((path, line_of(code, m.start()), 'a table clears itself when it grows (an attacker can trigger this to reset everybody\'s limits): use KeyedRateLimiter / RpcGuardCore'))
    if not has_handlers:
        return problems
    for m in FLOAT_TIME.finditer(code):
        window = code[max(0, m.start() - 200):m.end() + 200].lower()
        if 'limit' in window or 'next' in window or 'cooldown' in window or 'interval' in window:
            problems.append((path, line_of(code, m.start()), 'a float game-time clock feeds a limiter: use NetRpcGuard (monotonic long milliseconds)'))
    return problems


def read_corpus(path):
    """Cases of the shared corpus: '### name | expect=N [| contains=text]' then the C# source up to the next '###' line."""
    cases, current = [], None
    with open(path, encoding='utf-8') as f:
        for line in f.read().split('\n'):
            if line.startswith('###'):
                if current:
                    cases.append(current)
                parts = [p.strip() for p in line[3:].split('|')]
                current = {'name': parts[0], 'expect': 0, 'contains': None, 'source': []}
                for p in parts[1:]:
                    if p.startswith('expect='):
                        current['expect'] = int(p[len('expect='):])
                    elif p.startswith('contains='):
                        current['contains'] = p[len('contains='):]
            elif current is not None:
                current['source'].append(line)
    if current:
        cases.append(current)
    for c in cases:
        c['source'] = '\n'.join(c['source'])
    return cases


def run_corpus(path):
    bad = 0
    cases = read_corpus(path)
    for c in cases:
        found = check_source('corpus.cs', c['source'])
        ok = len(found) == c['expect'] and (c['contains'] is None or any(c['contains'] in msg for _, _, msg in found))
        if not ok:
            bad += 1
            print('CORPUS MISMATCH: %s: expected %d finding(s)%s, got %d: %s' % (c['name'], c['expect'], ' containing "%s"' % c['contains'] if c['contains'] else '', len(found), [m for _, _, m in found]))
    print('-- corpus: %d case(s), %d mismatch(es) --' % (len(cases), bad))
    return 1 if bad else 0


def main(argv):
    if len(argv) > 1 and argv[1] == '--corpus':
        return run_corpus(argv[2] if len(argv) > 2 else os.path.join(os.path.dirname(os.path.abspath(__file__)), 'rpc_lint_corpus.txt'))
    roots = argv[1:] or [os.path.dirname(os.path.abspath(__file__))]
    found = []
    for r in roots:
        if os.path.isfile(r):
            found += check_file(r)
            continue
        for d, dirs, files in os.walk(r):
            dirs[:] = [x for x in dirs if x not in ('Library', 'Temp', 'obj', 'bin', '.git') and not x.endswith('~')]
            for fn in files:
                if fn.endswith('.cs'):
                    found += check_file(os.path.join(d, fn))
    seen = set()
    for path, line, msg in sorted(found):
        if (path, line, msg) in seen:
            continue
        seen.add((path, line, msg))
        print('%s:%d: %s' % (path, line, msg))
    print('-- %d finding(s) --' % len(seen))
    return 1 if seen else 0


if __name__ == '__main__':
    sys.exit(main(sys.argv))
