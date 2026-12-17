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

def _clean_text(s):
    if not s:
        return ''
    out = []
    for ch in str(s):
        if ch.isspace() or ord(ch) < 32:
            continue
        if ch in ('|', '｜'):
            continue
        out.append(ch)
    t = ''.join(out)
    t = re.sub(r'^[>》]{2,}', '', t)
    t = t.strip(':：;；,，。·')
    return t


def extract_text(result):
    """RapidOCR output: [[box, text, score], ...]; returns the text recognized in the selected area."""
    if not result:
        return None
    parts = []
    for it in result:
        try:
            parts.append(str(it[1]))
        except Exception:
            continue
    t = _clean_text(''.join(parts))
    return t or None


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
    text = extract_text(result)
    ms = int((time.time() - t0) * 1000)
    if text:
        return 'OK|%s|%d' % (text, ms)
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
