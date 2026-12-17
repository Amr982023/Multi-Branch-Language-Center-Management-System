"""Remove the WindowsDesktop framework entry from a test host's runtimeconfig.

The test project references LinguaCore.Infrastructure, which targets net9.0-windows
because it pulls in FlaUI. That drags a transitive Microsoft.WindowsDesktop.App
framework reference into the test host, and on Linux the host refuses to start when
it sees a framework it cannot find. Nothing under test touches FlaUI, so dropping the
entry is safe. Windows runs keep the entry untouched (the target is conditioned on OS).
"""

import json
import sys

for path in sys.argv[1:]:
    try:
        with open(path, encoding='utf-8') as handle:
            config = json.load(handle)
    except FileNotFoundError:
        continue

    frameworks = config.get('runtimeOptions', {}).get('frameworks')
    if not frameworks:
        continue

    kept = [f for f in frameworks if f.get('name') != 'Microsoft.WindowsDesktop.App']
    if len(kept) == len(frameworks):
        continue

    config['runtimeOptions']['frameworks'] = kept
    with open(path, 'w', encoding='utf-8') as handle:
        json.dump(config, handle, indent=2)
