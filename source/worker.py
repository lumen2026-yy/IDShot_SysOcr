# -*- coding: utf-8 -*-
"""IDShot OCR worker: stdin one image path per line -> stdout OK|<name>|<ms> or NO|<reason>|<ms>."""
import sys
import os
import re
import time
import traceback

BASE_DIR = os.path.dirname(os.path.abspath(__file__))
os.chdir(BASE_DIR)

sys.stdout.reconfigure(encoding='utf-8', newline='\n')
sys.stdin.reconfigure(encoding='utf-8')

_engine = None

def get_engine():
    global _engine
    if _engine is None:
        from rapidocr_onnxruntime import RapidOCR
        _engine = RapidOCR()
    return _engine

CJK = r'\u3400-\u4dbf\u4e00-\u9fff'
NAME_RE = re.compile(r'^[%s]{1,12}(?:·[%s]{1,12})*$' % (CJK, CJK))
LABEL_WORDS = ('姓名', '性别', '民族', '出生', '住址', '公民身份号码', '签发机关', '有效期限')
CUT_WORDS = ('性别', '民族', '出生', '住址', '公民身份号码', '签发机关', '有效期限')
PUNCT = '：:，,。.、;；-—_()（）[]【】|｜ '


def _clean_candidate(s):
    if not s:
        return ''
    raw = str(s).strip()
    # 截断到下一字段标签
    for kw in CUT_WORDS:
        idx = raw.find(kw)
        if idx > 0:
            raw = raw[:idx]
    raw = raw.strip()
    # 去标签前缀
    raw = re.sub(r'^姓\s*名\s*[:：]?\s*', '', raw)
    raw = raw.lstrip(PUNCT)
    # 按空白分词，点号作分隔
    parts = [p for p in raw.split() if p]
    if not parts:
        return ''
    out = parts[0]
    i = 1
    while i < len(parts):
        p = parts[i].strip(PUNCT)
        if p in ('·', '•', '・', '.', '．', '-') and i + 1 < len(parts):
            out += '·' + parts[i + 1].strip(PUNCT)
            i += 2
        else:
            break
    out = out.strip(PUNCT)
    out = out.replace('•', '·').replace('・', '·').replace('．', '·').replace('.', '·')
    out = re.sub(r'·+', '·', out)
    # 去掉首尾非姓名字符
    m = re.search(r'[%s·]' % CJK, out)
    if m:
        out = out[m.start():]
    m = re.search(r'[^%s·].*$' % CJK, out)
    if m:
        out = out[:m.start()]
    out = out.strip('·')
    return out


def _valid_name(s):
    if not s:
        return False
    if len(s) < 2 or len(s) > 20:
        return False
    for kw in LABEL_WORDS:
        if kw in s:
            return False
    if s in ('男', '女'):
        return False
    return bool(NAME_RE.match(s))


def extract_name(result):
    """RapidOCR output: [[box, text, score], ...]"""
    if not result:
        return None
    items = []
    for it in result:
        try:
            box = it[0]
            text = str(it[1])
            score = float(it[2]) if len(it) > 2 else 0.0
            xs = [float(p[0]) for p in box]
            ys = [float(p[1]) for p in box]
            items.append({
                'text': text, 'score': score,
                'x1': min(xs), 'y1': min(ys), 'x2': max(xs), 'y2': max(ys),
                'cy': (min(ys) + max(ys)) / 2.0,
                'h': max(ys) - min(ys),
                'x1': min(xs), 'x2': max(xs),
            })
        except Exception:
            continue
    if not items:
        return None

    # 第一轮：含「姓名」标签的框
    for it in items:
        compact = re.sub(r'\s+', '', it['text'])
        if '姓名' not in compact:
            continue
        rem = compact.split('姓名', 1)[1]
        # 先试同框剩余文本
        cand = _clean_candidate(rem)
        if _valid_name(cand):
            return cand
        # 否则取同行右侧框
        row = []
        for other in items:
            if other is it:
                continue
            if other['x1'] >= it['x2'] - 12 and abs(other['cy'] - it['cy']) <= max(it['h'], other['h'], 12.0) * 0.8:
                row.append(other)
        row.sort(key=lambda o: o['x1'])
        for o in row:
            cand = _clean_candidate(o['text'])
            if _valid_name(cand):
                return cand
            # 遇到下一字段停止
            if any(o['text'].find(kw) >= 0 for kw in CUT_WORDS):
                break

    # 第二轮：标签被拆为两字框
    for it in items:
        compact = re.sub(r'\s+', '', it['text'])
        if compact in ('姓名', '姓名:', '姓名：'):
            continue
    return None


def process(path):
    t0 = time.time()
    import numpy as np
    import cv2
    data = np.fromfile(path, dtype=np.uint8)
    img = cv2.imdecode(data, cv2.IMREAD_COLOR)
    if img is None:
        return 'NO|decode_failed|0'
    h, w = img.shape[:2]
    # 小图放大
    scale = max(1.0, min(2.0, 1400.0 / float(max(w, 1))))
    if scale > 1.01:
        img = cv2.resize(img, None, fx=scale, fy=scale, interpolation=cv2.INTER_CUBIC)
    engine = get_engine()
    result, _elapse = engine(img)
    name = extract_name(result)
    ms = int((time.time() - t0) * 1000)
    if name:
        return 'OK|%s|%d' % (name, ms)
    return 'NO|not_found|%d' % ms


def main():
    # 启动预热
    try:
        get_engine()
    except Exception:
        sys.stderr.write(traceback.format_exc())
        sys.stderr.flush()
    for line in sys.stdin:
        path = line.strip().strip('"')
        if not path:
            continue
        if path == '__quit__':
            break
        try:
            if not os.path.isfile(path):
                sys.stdout.write('NO|file_not_found|0\n')
            else:
                sys.stdout.write(process(path) + '\n')
        except Exception as e:
            sys.stdout.write('NO|error|0\n')
            try:
                sys.stderr.write(traceback.format_exc())
                sys.stderr.flush()
            except Exception:
                pass
        sys.stdout.flush()


if __name__ == '__main__':
    main()
