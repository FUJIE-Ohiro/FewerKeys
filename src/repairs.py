"""Conservative Chinese restarts. Only remove an explicit, aligned replacement."""
import re

# A correction marker alone is not evidence that an earlier fact can be removed.
# Require a pause and an explicit restart. A plain request to change a value
# ("原价一百元，改成八十元") needs BOTH values.
MARK = re.compile(
    r'[，, \t]+(?:(?:(?:[哦噢啊呃嗯哎]|抱歉|对不起|等等)[，, \t]*)?'
    r'(?:(?:刚才|刚刚)?我?(?:[说记数]错了|说反了|口误)|不对|不(?=[，, ]+(?:是|应该))|(?<=[哦噢啊])不)'
    r'[，, \t]+(?:改成|改为|应该是|应该|是)?'
    r'|[哦噢][，, \t]*(?:改成|改为)|抱歉[，, \t]+应该是)[ \t]*'
    r'|[，, \t]*[哦噢]?不对(?:改成|改为|应该是)[ \t]*')
EXPLICIT = re.compile(r'说错了|口误|说反了|改成|改为|换成|不对|抱歉[，, ]+应该是')
QUOTE = re.compile(r'["“”「」『』‘’\x60]|原话|原样|照抄|逐字')
PERIOD = re.compile(r'上午|下午|晚上|中午|凌晨|早上|傍晚')
HOUR = r'(?:[0-9]{1,2}|[一二三四五六七八九十两]{1,3})'
CLOCK = (r'(?:(?:' + PERIOD.pattern + r')[ \t]*)?' + HOUR +
         r'(?:点(?:半|[0-9]{1,2}分|[一二三四五六七八九十]{1,3}分|[零一二三四五]?十[一二三四五六七八九]?|零[一二三四五六七八九])?|[:：][0-5][0-9])')
COUNT = r'(?:\d+(?:\.\d+)?|[零〇一二三四五六七八九十百千万两]{1,8})'
UNIT = (r'分钟|小时|毫升|毫克|公斤|千克|厘米|毫米|公里|个月|万元|美元|人民币|'
        r'件|份|码|箱|本|瓶|张|个|台|套|位|人|天|年|月|号|日|元|块|斤|米|克|次|页|层|组|楼|杯|包|袋|辆|间|倍|条|排|座|把|卷|'
        r'mm|cm|nm|kg|mg|mL|GB|MB|%')
# Avoid matching the suffix of an identifier, a signed amount or a decimal.
BOUNDARY = r'(?<![A-Za-z0-9_.:：+\-−零〇一二三四五六七八九十百千万两])'
TYPES = (
    CLOCK,
    r'(?:本|下下?|这|上上?)?(?:周|星期|礼拜)[一二三四五六日天]',
    PERIOD.pattern,
    r'(?:今天|明天|后天|大后天)',
    HOUR + r'[ \t]*月[ \t]*' + HOUR + r'[ \t]*[日号]',
    COUNT + r'[ \t]*(?P<unit>' + UNIT + r')',
    r'[浅深淡亮暗墨粉天]?[红橙黄绿青蓝紫黑白灰棕褐金银粉米咖]色',
)
# The old and new values must share any trailing phrase ("...点出发").
PAIR = [(re.compile(BOUNDARY + r'(?P<value>' + t + r')[ \t]*(?P<tail>[\u4e00-\u9fff]{0,8})$'),
         re.compile(r'(?P<value>' + t + r')')) for t in TYPES]
DESTINATION = re.compile(r'(?P<verb>寄到|送到|发到|送去|寄去|飞往|开往|发给|交给|转给|寄给|'
                         r'约在|定在|去|在|到)(?P<place>[\u4e00-\u9fff]{2,6})$')
NEG = re.compile(r'不|别|没|无|勿|未|禁止')


def value_change(left, right):
    for before, after in PAIR:
        old = before.search(left)
        if not old:
            continue
        prefix = left[:old.start()]
        # Accept a repeated verb or phrase only if it is identical on both sides.
        replacement = right
        new = after.match(right)
        if not new:
            for length in range(min(6, len(prefix.rstrip())), 0, -1):
                head = prefix.rstrip()[-length:]
                if right.startswith(head):
                    replacement = right[length:].lstrip()
                    new = after.match(replacement)
                    if new:
                        break
        if not new:
            continue
        if old.groupdict().get('unit') != new.groupdict().get('unit'):
            continue
        if not replacement[new.end():].lstrip().startswith(old['tail']) or NEG.search(old['tail']):
            continue
        # A missing period in a correction inherits the earlier one.
        period = PERIOD.match(old['value'])
        if period and old['value'] != period.group() and not PERIOD.match(replacement):
            prefix += period.group()
        week = re.match(r'(本|下下?|这|上上?)(周|星期|礼拜)', old['value'])
        if week and replacement.startswith(('周', '礼拜', '星期')):
            prefix += week.group(1)
        return prefix + replacement
    return None


def destination_change(left, right):
    old = DESTINATION.search(left)
    if not old or NEG.search(old.group()):
        return None
    verb, place = old['verb'], old['place']
    # Single prepositions and travel verbs are ambiguous unless actually repeated.
    if right.startswith(verb):
        right = right[len(verb):]
    elif not (verb.endswith('给') and re.fullmatch(r'[小老][\u4e00-\u9fff]', place)
              and re.fullmatch(r'[小老][\u4e00-\u9fff]', right)):
        return None
    if not re.fullmatch(r'[\u4e00-\u9fff]{2,6}', right):
        return None
    if re.search(r'[了和或也再]|[一二三四五六七八九十]', place + right):
        return None
    # A shorter destination may be only the corrected part of a compound name.
    # Preserve the site for a directional correction; refuse other partial names.
    direction = r'[东南西北正侧前后](门|站|区|楼|口|厅|岸)'
    suffix = re.search(direction + '$', place)
    if suffix and re.fullmatch(direction, right) and right.endswith(suffix[1]):
        return left[:-len(suffix[0])] + right
    if len(right) < len(place) and len(place) > 3:
        return None
    return left[:old.start('place')] + right


def repair(text):
    if QUOTE.search(text):
        return text
    matches = list(MARK.finditer(text))
    if len(matches) != 1:
        return text
    marker = matches[0]
    left, rest = text[:marker.start()], text[marker.end():]
    right = re.split(r'[，,。；;！？!?\n]', rest, maxsplit=1)[0].rstrip()
    if not right or NEG.search(right) or re.search(r'\d[,，]\d|[+\-−]\s+\d', left):
        return text
    # Leave ambiguous negatives, alternatives, and instructions about editing alone.
    context = re.split(r'[，,。；;！？!?\n]', left)[-1]
    if NEG.search(context) or re.search(r'还是|或者|原来|原本|原定|原价|从.+到|之前|如果|假如', context):
        return text
    result = value_change(left, right) or destination_change(left, right)
    return text if result is None else result + rest[len(right):]
