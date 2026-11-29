#!/usr/bin/env python3
"""把整本 txt 小说按「卷 / 章」结构转换成墨匠工程文件（.mojiang）。

用法:
    py txt_to_mojiang.py <input.txt> [output.mojiang] [title] [author]

识别的章节标题形式（行首，无缩进，章号与标题间须有空格）:
    第一章 山边小村
    第三卷 魔道入侵                      （纯卷标题行）
    第三卷 第三百六十章 半路劫人          （卷号 + 章号）
    第四卷 风起海外 第三百六十四章 孤岛、巨舟（卷号 + 卷名 + 章号 + 章名）

正文直接写入每章 rtf（RichEditBox 兼容，非 ASCII 不转义，仅转义 \\ { }）。
人物不自动提取（可用 --char 姓名,姓名 追加）。
"""

import json
import re
import sys
import uuid
from pathlib import Path

NUM = r'[0-9零一二三四五六七八九十百千万两]+'
RE_VOLCHAP = re.compile(rf'^第({NUM})卷\s*(.*?)\s*(?:第)?({NUM})章\s*(.*)$')
RE_VOL = re.compile(rf'^第({NUM})卷\s*(.+)$')
RE_CHAP = re.compile(rf'^第({NUM})章[ 　]+(.*)$')
RE_CHAP_BARE = re.compile(rf'^第({NUM})章\s*$')
CN = {'零': 0, '一': 1, '二': 2, '两': 2, '三': 3, '四': 4, '五': 5,
      '六': 6, '七': 7, '八': 8, '九': 9}


def cn2int(s: str) -> int:
    if s.isdigit():
        return int(s)
    result, cur = 0, 0
    for ch in s:
        if ch in CN:
            cur = CN[ch]
        elif ch == '十':
            result += (cur or 1) * 10
            cur = 0
        elif ch == '百':
            result += (cur or 1) * 100
            cur = 0
        elif ch == '千':
            result += (cur or 1) * 1000
            cur = 0
        elif ch == '万':
            result = (result + cur) * 10000
            cur = 0
    return result + cur


def esc_rtf(text: str) -> str:
    return re.sub(r'([\\{}])', r'\\\1', text)


def to_rtf(paragraphs) -> str:
    parts = ['{\\rtf1\\ansi\\deff0{\\fonttbl{\\f0\\fnil\\fcharset134 Microsoft YaHei UI;}}',
             '\\fs33\\pard\\sa60 ']
    for p in paragraphs:
        parts.append(esc_rtf(p))
        parts.append('\\par ')
    parts.append('}')
    return ''.join(parts)


def read_text(path: Path) -> str:
    data = path.read_bytes()
    for enc in ('utf-8-sig', 'utf-8', 'gb18030'):
        try:
            return data.decode(enc)
        except UnicodeDecodeError:
            continue
    return data.decode('gb18030', errors='replace')


def new_id() -> str:
    return str(uuid.uuid4())


def convert(src: Path, dst: Path, title: str, author: str, extra_chars) -> dict:
    lines = read_text(src).splitlines()

    volumes = []          # [{id,title,chapters}]
    vol_by_num = {}       # 卷号 int -> volume dict
    current_volume = None
    current_chapter = None

    def ensure_volume(num_cn: str, name: str):
        nonlocal current_volume
        num = cn2int(num_cn)
        vol = vol_by_num.get(num)
        if vol is None:
            vol = {'id': new_id(), 'title': '', 'chapters': []}
            vol_by_num[num] = vol
            volumes.append(vol)
        current_volume = vol
        label = f'第{num_cn}卷'
        if name:
            label += f' {name}'
        if not vol['title']:
            vol['title'] = label
        elif name and vol['title'].endswith(label.replace(f' {name}', '')) and name not in vol['title']:
            vol['title'] = label
        return vol

    def new_chapter(num_cn: str, name: str):
        nonlocal current_chapter
        if current_volume is None:
            ensure_volume('一', '')
        heading = f'第{num_cn}章'
        if name:
            heading += f' {name}'
        current_chapter = {
            'id': new_id(),
            'title': heading[:40],
            'status': '已完成',
            'pov': '', 'tags': '',
            'summary': '', 'notes': '',
            'rtf': '',
        }
        current_volume['chapters'].append(current_chapter)
        return current_chapter

    skipped = 0
    for raw in lines:
        line = raw.rstrip()
        stripped = line.strip()
        if not stripped or set(stripped) <= set('-—＝=_·*# '):
            continue
        indented = line[:1] in (' ', '\t', '　', '　')

        m = RE_VOLCHAP.match(stripped)
        if m and not indented:
            vol_num, vol_name, chap_num, chap_name = m.group(1), m.group(2).strip(), m.group(3), m.group(4).strip()
            ensure_volume(vol_num, vol_name)
            new_chapter(chap_num, chap_name)
            continue

        m = RE_VOL.match(stripped)
        if m and not indented and '章' not in m.group(2)[:6]:
            # 纯卷标题行：只更新卷信息，不清空当前章节归属，
            # 避免正文中间重贴的卷标题把后续正文丢弃
            ensure_volume(m.group(1), m.group(2).strip())
            continue

        m = RE_CHAP.match(stripped) or RE_CHAP_BARE.match(stripped)
        if m and not indented:
            new_chapter(m.group(1), (m.group(2) if m.lastindex and m.lastindex > 1 else '').strip())
            continue

        # 正文段落
        if current_chapter is None:
            skipped += 1
            continue
        text = stripped
        if text and current_chapter['rtf']:
            pass
        current_chapter.setdefault('_paras', []).append(text)

    # 汇总正文与摘要
    total_chars = 0
    chapter_count = 0
    all_ids = []
    for vol in volumes:
        for ch in vol['chapters']:
            paras = ch.pop('_paras', [])
            ch['rtf'] = to_rtf(paras)
            ch['summary'] = (paras[0][:60] + '…') if paras and len(paras[0]) > 60 else (paras[0] if paras else '')
            n = sum(len(p.strip()) for p in paras)
            total_chars += n
            chapter_count += 1
            all_ids.append(ch['id'])

    characters = []
    for name, color in extra_chars:
        characters.append({
            'id': new_id(), 'name': name, 'role': '主角', 'description': '',
            'tags': '', 'color': color, 'voice': '', 'appearance': '', 'personality': '',
            'speech': '', 'background': '', 'goal': '', 'arc': '',
            'chapterIds': all_ids, 'x': 0, 'y': 0,
        })

    project = {
        'format': 'mojiang-project',
        'formatVersion': 1,
        'title': title,
        'author': author,
        'synopsis': '',
        'volumes': volumes,
        'characters': characters,
        'relationships': [], 'worldTerms': [], 'notes': [],
        'timelineEvents': [], 'scenes': [],
        'dailyGoal': 2000, 'todayBase': 0, 'todayDate': '',
    }
    dst.write_text(json.dumps(project, ensure_ascii=False, indent=2), encoding='utf-8')
    return {'volumes': len(volumes), 'chapters': chapter_count,
            'chars': total_chars, 'skipped': skipped,
            'size': dst.stat().st_size, 'out': str(dst)}


def main():
    if len(sys.argv) < 2:
        print(__doc__)
        sys.exit(1)
    src = Path(sys.argv[1])
    dst = Path(sys.argv[2]) if len(sys.argv) > 2 else src.with_suffix('.mojiang')
    title = sys.argv[3] if len(sys.argv) > 3 else src.stem
    author = sys.argv[4] if len(sys.argv) > 4 else ''
    chars = []
    for arg in sys.argv[5:]:
        if arg.startswith('--char='):
            for i, name in enumerate(arg[len('--char='):].split(',')):
                if name.strip():
                    chars.append((name.strip(), '#5B5BD6' if i == 0 else '#2E9E6B'))
    stats = convert(src, dst, title, author, chars)
    print(f"volumes={stats['volumes']} chapters={stats['chapters']} chars={stats['chars']} "
          f"orphanLines={stats['skipped']} size={stats['size'] / 1e6:.1f}MB -> {stats['out']}")


if __name__ == '__main__':
    main()
