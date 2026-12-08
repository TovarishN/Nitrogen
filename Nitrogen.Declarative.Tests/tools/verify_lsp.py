"""Real CLI/LSP smoke check; run after building Nitrogen.Cli."""
import json
import pathlib
import queue
import subprocess
import threading
import time

root = pathlib.Path(__file__).resolve().parents[2]
workspace = root / 'examples/Counter'
source = (workspace / 'counter.machine').read_text()
uri = (workspace / 'counter.machine').as_uri()
messages = queue.Queue()
p = subprocess.Popen(['dotnet', str(root / 'Nitrogen.Cli/bin/Debug/net10.0/nitrogen.dll'),
                      'lsp', '--config', str(workspace / 'nitrogen.json')], stdin=subprocess.PIPE,
                     stdout=subprocess.PIPE, stderr=subprocess.PIPE)

def read():
    try:
        while True:
            headers = {}
            while True:
                line = p.stdout.readline()
                if not line:
                    return
                if line == b'\r\n':
                    break
                name, value = line.decode().split(':', 1)
                headers[name.lower()] = value.strip()
            messages.put(json.loads(p.stdout.read(int(headers['content-length']))))
    finally:
        messages.put({'reader_closed': True})

threading.Thread(target=read, daemon=True).start()

def send(method, params, request_id=None):
    body = dict(jsonrpc='2.0', method=method, params=params)
    if request_id is not None:
        body['id'] = request_id
    data = json.dumps(body).encode()
    p.stdin.write(f'Content-Length: {len(data)}\r\n\r\n'.encode() + data)
    p.stdin.flush()

def wait(predicate):
    deadline = time.monotonic() + 30
    while time.monotonic() < deadline:
        msg = messages.get(timeout=max(.01, deadline-time.monotonic()))
        if predicate(msg):
            return msg
        if msg.get('reader_closed'):
            raise RuntimeError('LSP stopped: ' + p.stderr.read().decode())
    raise TimeoutError('LSP response timeout')

def diagnostics(version, error):
    return wait(lambda m: m.get('method') == 'textDocument/publishDiagnostics'
                and m['params']['uri'] == uri
                and m['params'].get('version') == version
                and any(d.get('code') == 'DM0010' for d in m['params']['diagnostics']) == error)

try:
    send('initialize', {'processId': None, 'rootUri': workspace.as_uri(), 'capabilities': {}}, 1)
    wait(lambda m: m.get('id') == 1)
    send('initialized', {})
    send('textDocument/didOpen', {'textDocument': {'uri': uri, 'languageId': 'machine', 'version': 1, 'text': source}})
    diagnostics(1, False)
    invalid = source.replace('set count = Core.Add(count, event.Amount);', 'set count = "bad";')
    assert invalid != source
    send('textDocument/didChange', {'textDocument': {'uri': uri, 'version': 2}, 'contentChanges': [{'text': invalid}]})
    error = diagnostics(2, True)
    assert next(d for d in error['params']['diagnostics'] if d.get('code') == 'DM0010')['range']['start']['line'] > 0
    send('textDocument/didChange', {'textDocument': {'uri': uri, 'version': 3}, 'contentChanges': [{'text': source}]})
    diagnostics(3, False)
    send('textDocument/didClose', {'textDocument': {'uri': uri}})
    send('shutdown', {}, 2)
    wait(lambda m: m.get('id') == 2)
    send('exit', {})
    p.wait(timeout=10)
    assert p.returncode == 0, p.returncode
    print('PASS: real LSP didOpen, unsaved didChange DM0010 with range, fixing edit clears, close/shutdown')
finally:
    if p.poll() is None:
        p.kill()
        p.wait()
