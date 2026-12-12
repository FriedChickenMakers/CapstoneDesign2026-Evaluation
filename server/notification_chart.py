"""Paired notification times for the private dashboard and its presentation view."""
from datetime import datetime
from statistics import median
from html import escape
import math

from server.analytics import KST

MAX_CHART_DAYS = 20
MINUTES_PER_DAY = 1440


def local_time(ms):
    return datetime.fromtimestamp(ms / 1000, KST)


def minute_on_post_day(stamp, post_day):
    # Keep an after-midnight click to the right of the preceding evening's post.
    return ((stamp.date() - post_day).days * MINUTES_PER_DAY + stamp.hour * 60
            + stamp.minute + stamp.second / 60 + stamp.microsecond / 60000000)


def clock_label(minutes):
    day, minute = divmod(minutes, MINUTES_PER_DAY)
    prefix = f"{day:+d}일 " if day else ""
    return f"{prefix}{minute // 60:02d}:{minute % 60:02d}"


def duration_label(ms):
    if ms is None:
        return "—"
    if ms < 60000:
        return "1초 미만" if 0 < ms < 1000 else f"{int(ms // 1000)}초"
    minutes = f"{ms / 60000:,.1f}"
    return minutes.rstrip("0").rstrip(".") + "분"


def scheduled_time(row):
    return local_time(row["scheduled"]) if row.get("scheduled") else None


def day_time(stamp, day):
    if stamp is None:
        return "—"
    delta = (stamp.date() - day).days
    return stamp.strftime("%H:%M") + (f"({delta:+d})" if delta else "")


def time_ticks(low, high):
    # At least an hour of context, with round clock ticks shared by all displayed dates.
    padding = max(5, (60 - (high - low)) / 2)
    start, end = low - padding, high + padding
    if low >= 0:
        start = max(0, start)
    if high < MINUTES_PER_DAY:
        end = min(MINUTES_PER_DAY, end)
    steps = (10, 15, 30, 60, 120, 180, 240, 360, 720, 1440)
    target = (end - start) / 5
    step = next((s for s in steps if s >= target), max(MINUTES_PER_DAY, math.ceil(target / MINUTES_PER_DAY) * MINUTES_PER_DAY))
    return range(math.floor(start / step) * step, (math.ceil(end / step) + 1) * step, step)


def calendar_plot(dates, groups, minutes, cutoff):
    """Group each reminder's scheduled, posted and clicked times by its post day."""
    canvas_width = min(1362, max(410, 122 + len(dates) * 66))
    left, right, top, bottom = 97, canvas_width - 14, 23, 298
    width = (right - left) / len(dates)
    # An empty period still has dated columns but no invented observations.
    upper = max(minutes) if minutes else MINUTES_PER_DAY
    ticks = time_ticks(min(minutes), upper) if minutes else range(0, MINUTES_PER_DAY + 1, 360)
    def y(minute):
        return bottom - (minute - ticks[0]) * (bottom - top) / (ticks[-1] - ticks[0])

    density = "tiny" if len(dates) <= 3 else "short" if len(dates) <= 7 else "medium" if len(dates) <= 14 else "long"
    parts = [f'<svg class="notification-calendar {density}" viewBox="0 0 {canvas_width} 489" role="img" '
             'aria-label="가로축은 알림 게시일, 세로축은 한국시간입니다. 날짜별 정확한 값은 아래 표에서 확인할 수 있습니다.">'
             '<title>기록일별 알림 예약, 실제 게시, 첫 클릭과 직접 미션 완료</title>']
    for tick in ticks:
        pos = y(tick)
        label = "24:00" if tick == MINUTES_PER_DAY and (not minutes or upper < tick) else clock_label(tick)
        parts.append(f'<line class="clock-grid" x1="{left}" x2="{right}" y1="{pos:.2f}" y2="{pos:.2f}"/>'
                     f'<text class="time-label" x="{left-13}" y="{pos+5:.2f}" text-anchor="end">{label}</text>')
    offsets = (77, 101, 125, 149, 173)
    for offset, label in zip(offsets, ("예약", "실제 게시", "첫 클릭", "반응 시간", "직접 완료")):
        parts.append(f'<text class="value-label" x="{left-13}" y="{bottom+offset}" text-anchor="end">{label}</text>')
    for index, day in enumerate(dates):
        x = left + (index + .5) * width
        items = groups[day]
        rows, direct = items["alarms"], items["direct"]
        slots = len(rows) + len(direct)
        parts.append(f'<g class="calendar-day" data-date="{day.isoformat()}">')
        if day == cutoff:
            parts.append(f'<rect class="cutoff-column" x="{x-width/2:.2f}" y="{top-8}" width="{width:.2f}" height="{bottom-top+191}"/>')
        # Leave some empty space between adjacent days, including repeated posts.
        for j, (post, click, row) in enumerate(rows):
            center = x + ((j + .5) / slots - .5) * width * .78
            offset = min(8, .18 * width / slots)
            col = center + offset
            scheduled = scheduled_time(row)
            py = y(minute_on_post_day(post, day))
            detail = ((f'{scheduled:%m.%d %H:%M:%S} 예약 · ' if scheduled else '예약 미관측 · ') +
                      f'{post:%m.%d %H:%M:%S} 실제 게시 · ' +
                      (f'{click:%m.%d %H:%M:%S} 클릭 · {duration_label(row["delay"])}' if click else row["status"]))
            radius = min(7, max(2, width * .35 / slots))
            parts.append(f'<g class="notification-pair"><title>{escape(detail)}</title>')
            if scheduled is not None:
                sx = center - offset
                sy = y(minute_on_post_day(scheduled, day))
                r = min(5, offset * .7)
                parts.append(f'<line class="posting-span" x1="{sx:.2f}" x2="{col:.2f}" y1="{sy:.2f}" y2="{py:.2f}"/>'
                             f'<rect class="scheduled-mark" x="{sx-r:.2f}" y="{sy-r:.2f}" width="{2*r:.2f}" height="{2*r:.2f}"/>')
            if click is not None:
                cy = y(minute_on_post_day(click, day))
                parts.append(f'<line class="response-span" x1="{col:.2f}" x2="{col:.2f}" y1="{py:.2f}" y2="{cy:.2f}"/>')
            parts.append(f'<circle class="post-mark" cx="{col:.2f}" cy="{py:.2f}" r="{radius:.2f}"/>')
            if click is not None:
                parts.append(f'<circle class="click-mark" cx="{col:.2f}" cy="{cy:.2f}" r="{radius * .72:.2f}"/>')
            parts.append('</g>')
        for j, (at, mission, before) in enumerate(direct, start=len(rows)):
            col = x + ((j + .5) / slots - .5) * width * .78
            height = y(minute_on_post_day(local_time(at), day))
            label = "일일 알림 전 직접 완료" if before else "직접 완료 · 게시 시각 미확인"
            css = "before" if before else "unconfirmed"
            r = min(8, max(2.5, width * .35 / slots))
            parts.append(f'<path class="direct-mark {css}" d="M{col:.2f} {height-r:.2f} '
                         f'l{r:.2f} {r*1.7:.2f}h{-2*r:.2f}z">'
                         f'<title>{local_time(at):%m.%d %H:%M:%S} {mission} {label}</title></path>')
        if not rows and not direct:
            observed = escape(" · ".join(sorted(items["labels"])))
            brief = next((name for name in ("알림 차단", "게시 실패", "알림 클릭", "알림 예정", "미션", "추천", "방문")
                          if name in items["labels"]), "기타 기록")
            parts.append(f'<text class="calendar-weekday" x="{x:.2f}" y="{bottom-12}" text-anchor="middle">'
                         f'<title>{observed}</title>{brief}</text><path class="no-post" d="M{x-4:.2f} {bottom+1}h8"/>')
        weekday = "월화수목금토일"[day.weekday()]
        parts.append(f'<text class="calendar-date" x="{x:.2f}" y="{bottom+26}" text-anchor="middle">{day:%m/%d}</text>'
                     f'<text class="calendar-weekday" x="{x:.2f}" y="{bottom+46}" text-anchor="middle">{weekday}</text>')
        if len(rows) == 1:
            post, click, alarm = rows[0]
            values = (day_time(scheduled_time(alarm), day), day_time(post, day), day_time(click, day), duration_label(alarm["delay"]))
        elif rows:
            values = (f"{sum(bool(row.get('scheduled')) for _, _, row in rows)}건", f"{len(rows)}건",
                      f"{sum(click is not None for _, click, _ in rows)}건", "상세표")
        else:
            values = ("—", "—", "—", "—")
        direct_text = (local_time(direct[0][0]).strftime("%H:%M") if len(direct) == 1 else
                       f"{len(direct)}건" if direct else "—")
        for offset, value in zip(offsets, values + (direct_text,)):
            parts.append(f'<text class="calendar-value" x="{x:.2f}" y="{bottom+offset}" text-anchor="middle">{value}</text>')
        parts.append('</g>')
    return ''.join(parts) + '</svg>'


def calendar_rows(data):
    groups = {day: {"alarms": [], "direct": sorted(data["direct"].get(day, [])),
                    "labels": data["observed_days"].get(day, set())}
              for day in list(data["days"])[-MAX_CHART_DAYS:]}
    for row in reversed(data["alarms"]):
        if not row["daily"] or row["posted"] is None:
            continue
        post = local_time(row["posted"])
        if post.date() in groups:
            click = local_time(row["clicked"]) if row["clicked"] is not None else None
            groups[post.date()]["alarms"].append((post, click, row))
    return groups


def notification_figure(label, groups, demo, heading="h2"):
    window = list(groups)
    dates = [day for day, items in groups.items() if any(items.values())]
    minutes = [minute_on_post_day(t, day) for day, items in groups.items() for post, click, row in items["alarms"]
               for t in (scheduled_time(row), post, click) if t is not None]
    minutes.extend(minute_on_post_day(local_time(at), day) for day, items in groups.items() for at, _, _ in items["direct"])
    delays = [row["delay"] for items in groups.values() for _, click, row in items["alarms"] if click is not None]
    count = sum(len(items["alarms"]) for items in groups.values())
    direct_count = sum(len(items["direct"]) for items in groups.values())
    early = sum(before for items in groups.values() for _, _, before in items["direct"])
    source = "시연용 합성 데이터" if demo else "베타 관측 데이터"
    parts = [f'<figure class="notification-figure"><header class="notification-heading"><div>'
             f'<{heading}>알림 예약 · 실제 게시 · 첫 클릭</{heading}><p>{escape(label)} <span>·</span> '
             f'{window[0]:%Y.%m.%d} – {window[-1]:%Y.%m.%d} · {len(window)}일 중 기록 {len(dates)}일</p></div>'
             f'<span class="data-source">{source}</span></header><dl class="notification-stats">']
    for name, value in (("알림 제공", f"{count}건"), ("클릭 확인", f"{len(delays)}건"),
                        ("클릭까지 중앙값", duration_label(median(delays) if delays else None))):
        parts.append(f'<div><dt>{name}</dt><dd>{value}</dd></div>')
    parts.append(f'<div><dt>초록색으로 표시한 직접 완료</dt><dd>{direct_count}건</dd>'
                 f'<dd class="direct-breakdown">게시 전 {early}건 · 게시 시각 미확인 {direct_count - early}건</dd></div>')
    parts.append('</dl>')
    if dates:
        parts.append('<div class="notification-legend"><span><i class="scheduled-key"></i>예약 시각</span>'
                     '<span><i class="post-key"></i>실제 게시</span>'
                     '<span><i class="click-key"></i>첫 클릭</span><span><b class="green-key">▲</b>알림 전 직접 완료</span>'
                     '<span><b class="green-key">△</b>직접 완료 · 게시 시각 미확인</span><small>한국시간 (KST)</small></div>'
                     '<div class="calendar-scroll" role="region" aria-label="기록일별 시간 그래프. 좁은 화면에서는 좌우로 이동하세요." tabindex="0">')
        parts.append(calendar_plot(dates, groups, minutes, window[-1]))
        parts.append('</div>')
    else:
        parts.append('<p class="notification-empty">이 기간에 관측된 기록이 없습니다.</p>')
    parts.append('<figcaption>가로축 한 칸은 기록이 있는 하루입니다. 점선은 예약부터 실제 게시까지, 실선은 게시부터 첫 유효 클릭까지입니다. '
                 '초록 삼각형은 알림 유입 없이 시작하고 완료한 미션입니다. <span class="scroll-help">옆으로 밀어 나머지 날짜를 보세요.</span></figcaption></figure>')
    return ''.join(parts)
