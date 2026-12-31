"""Validate language keys and formatting before packaging."""
from pathlib import Path
import re
import sys

root = Path(__file__).resolve().parent
errors = []
codes = re.findall(r'\["([\w-]+)"\]="', (root / 'Localization.cs').read_text(encoding='utf8'))
def strings(code):
    path = root / 'Languages' / (code + '.txt')
    if not path.is_file():
        errors.append(f'{code}: missing file')
        return {}
    data = {}
    for line in path.read_text(encoding='utf-8-sig').splitlines():
        key, sep, value = line.partition('=')
        if not sep or not value.strip() or key in data:
            errors.append(f'{code}: invalid line {key}')
        if '\ufffd' in value or re.search(r'Ã.|Â[\x80-\xbf]|Р[°±²µѓЃЏ]|С[–Ѓ]', value):
            errors.append(f'{code}: suspect encoding in {key}')
        data[key] = value
    return data

base = strings('en')
def protected(value):
    return sorted(re.findall(r'\{\d+\}|\\n|(?:\d+\.){3}(?:\d+|x)|\b(?:curip\.txt|setip\.txt|RTSP|SIYI|SDK|HM30|R1M|TCP|UDP|F11|Esc|65535|8554|main\.264)\b', value, re.ASCII))

for code in codes:
    data = strings(code)
    if not data: continue
    if list(data) != list(base):
        errors.append(f'{code}: key mismatch {set(data)^set(base)}')
    for key in base.keys() & data.keys():
        if protected(data[key]) != protected(base[key]):
            errors.append(f'{code}.{key}: {protected(data[key])} vs {protected(base[key])}')
        if re.sub(r'\{\d+\}', '', data[key]).count('{') or re.sub(r'\{\d+\}', '', data[key]).count('}'):
            errors.append(f'{code}.{key}: malformed placeholder')
    print(f'{code}: {len(data)} keys')

for src in [*root.glob('*.cs'), *root.glob('*.xaml')]:
    text = src.read_text(encoding='utf8')
    for key in re.findall(r'(?:\bT\("|DynamicResource UI\.|Message\(\w+, ")([a-zA-Z0-9]+)', text):
        if key not in base: errors.append(f'{src.name}: unknown key {key}')
    if src.name != 'Localization.cs' and re.search('[А-Яа-яІЇЄҐіїєґ]', text):
        errors.append(f'{src.name}: hardcoded localized text')

if errors:
    sys.exit('\n'.join(errors))
print(f'{len(codes)} language tables validated')
