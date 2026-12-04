"""Classifies the mutations of mutations.ps1 (mission OCE).

Usage: python mutres.py <out directory>

Reads <out>/mutation-status.jsonl (the last record of each entry). A tested entry is classified only when its status is
'tested', both of its .trx files exist and were written after the entry started, and the baseline of its variant is itself
complete and fresh: it is 'detected' when a test fails beyond the baseline's failures, 'survived' otherwise. Every other entry
is reported with its reason (interrupted, not-compilable, not-applicable, stale or missing results, baseline missing) and is
never counted as detected or survived.
"""
import datetime
import json
import os
import sys
import xml.etree.ElementTree as ET

NS = '{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}'


def failed_tests(path):
    """Returns the names of the failed tests of a .trx file."""
    root = ET.parse(path).getroot()
    return {r.get('testName') for r in root.iter(NS + 'UnitTestResult') if r.get('outcome') == 'Failed'}


def fresh(path, started):
    """Whether a result file exists and was written after the entry started."""
    if not os.path.exists(path):
        return False
    written = datetime.datetime.fromtimestamp(os.path.getmtime(path), tz=datetime.timezone.utc)
    return written >= started


def load(directory):
    """Returns the last status record of each entry, in order of first appearance."""
    records = {}
    with open(os.path.join(directory, 'mutation-status.jsonl'), encoding='utf-8-sig') as handle:
        for line in handle:
            if line.strip():
                record = json.loads(line)
                records[record['id']] = record
    return records


def complete(record):
    """Returns the failures of a complete, fresh entry, or the reason it is not."""
    started = datetime.datetime.fromisoformat(record['started']).astimezone(datetime.timezone.utc)
    if record['status'] not in ('tested', 'baseline'):
        return None, record['status']
    if not fresh(record['unitTrx'], started) or not fresh(record['securityTrx'], started):
        return None, 'stale-or-missing-results'
    return failed_tests(record['unitTrx']) | failed_tests(record['securityTrx']), None


def main():
    records = load(sys.argv[1])
    baselines = {}
    for record in records.values():
        if record['status'] == 'baseline':
            failures, reason = complete(record)
            baselines[record['variant']] = failures if reason is None else reason
    summary = {}
    for record in records.values():
        if record['status'] == 'baseline':
            continue
        failures, reason = complete(record)
        base = baselines.get(record['variant'])
        if reason is None and not isinstance(base, set):
            reason = 'baseline-missing' if base is None else 'baseline-' + base
        if reason is not None:
            verdict, extra = 'not-classified', reason
        else:
            new = sorted(failures - base)
            verdict, extra = ('detected' if new else 'survived'), f'{len(new)} new failure(s)' + (': ' + ', '.join(new[:4]) if new else '')
        summary[verdict] = summary.get(verdict, 0) + 1
        print(f"{record['id']} [{record['variant']}] {verdict} ({extra}) codes={record['codes']}")
    print('summary', summary)


main()
