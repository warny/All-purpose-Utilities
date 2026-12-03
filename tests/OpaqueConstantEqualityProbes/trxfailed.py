"""Lists the failed tests of trx files (mission OCE mutations)."""
import sys
import xml.etree.ElementTree as ET
ns = {'t': 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'}
failed, total = set(), 0
for path in sys.argv[1:]:
    try:
        root = ET.parse(path).getroot()
    except Exception as exc:
        print('UNREADABLE', path, exc)
        continue
    for r in root.iter('{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}UnitTestResult'):
        total += 1
        if r.get('outcome') == 'Failed':
            failed.add(r.get('testName'))
print('total', total, 'failed', len(failed))
for name in sorted(failed):
    print('F', name)
