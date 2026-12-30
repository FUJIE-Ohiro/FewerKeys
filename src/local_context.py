"""Bounded, single-take context for local cleanup. No access to other apps or history."""
import re

STYLES = {
    'default': '',
    'concise': '用简短自然的句子，保留每个要求、条件和数字，不作摘要。',
    'formal': '措辞正式、礼貌，保留原来的称呼和语气，不另加问候或落款。',
    'faithful': '尽量保留原话和用词，只做必要的标点、重复和明确改口整理。',
}
# Only complete word pairs from the private panel. Instructions, URLs and
# punctuation are not word data. Never feed a whole dictionary to the model.
TERM = re.compile(r'(?:[\u4e00-\u9fff]{2,6}|[a-zA-Z]+(?: [a-zA-Z]+){0,2})')
SKIP = re.compile(r'\d|[@＠#<>/\\_=%]|密码|验证码|口令|密钥|地址|银行卡|邮箱|电话|账号|转账|支付|'
                  r'\b(?:password|account|token|secret|address|email|ssn|otp|key)\b', re.I)
MAX_BASE = 1600
MAX_PAIRS = 3
MAX_CHARS = 112
RULE = '下列每对词读音接近。结合整句语义、语法和习惯搭配，选最符合原意的一种写法。两者都合理、原词是人名或称呼、或说话人在引用时，沿用原话。不可添加未提及的信息。'


def clean_pairs(rows):
    if not isinstance(rows, (list, tuple)) or len(rows) > 64:
        return ()
    valid = []
    for row in rows:
        if not isinstance(row, (list, tuple)) or len(row) != 2 or not all(
                isinstance(x, str) and 2 <= len(x) <= 24 and TERM.fullmatch(x) for x in row):
            return ()
        valid.append(tuple(row))
    return tuple(valid)


def mentions(text, term):
    if term.isascii():
        return bool(re.search(r'(?<![A-Za-z])'+re.escape(term)+r'(?![A-Za-z])', text))
    return term in text


def choose(text, pairs):
    if SKIP.search(text):
        return ()
    result, size = [], 0
    for index, (a, b) in enumerate(pairs):
        if a == b or not mentions(text, a) or text.count(a) != 1 or mentions(text, b):
            continue
        if len(text.strip(' ，。,.!?！？')) < len(a)+2 or any(mark in text for mark in '“”「」‘’《》"'):
            continue
        if any(s in t or t in s for ix in result for s in pairs[ix] for t in (a,b)):
            continue
        size += len(a) + len(b) + 3
        if size > MAX_CHARS:
            break
        result.append(index)
        if len(result) == MAX_PAIRS:
            break
    return tuple(result)


def compose(base, text, pairs=(), style='default'):
    indices = choose(text, pairs)
    if style in STYLES and STYLES[style]:
        base += '\n本次风格：' + STYLES[style]
    if indices:
        base += '\n' + RULE + '\n' + '；'.join(' / '.join(pairs[i]) for i in indices)
    return base, indices


def changes(text, result, pairs, indices):
    """Only unambiguous substitutions for which we can build an inverse."""
    return tuple(i for i in indices if pairs[i][0] not in result and
                 result.count(pairs[i][1]) == 1 and mentions(result, pairs[i][1]) and
                 pairs[i][1] not in text and pairs[i][0] in text)
