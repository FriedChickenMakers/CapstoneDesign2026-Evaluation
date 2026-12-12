"""Server-rendered, script-free Korean pages for the beta analytics console."""
from datetime import datetime
from html import escape
import math
from urllib.parse import urlencode

from server.analytics import KST
from server.notification_chart import MAX_CHART_DAYS, calendar_rows, duration_label, notification_figure

BASE = "/analytics/"
NOTIFICATION_DEMO = BASE + "demo/notification"
PAGE_SIZE = 25
ARMS = {"control": "대조군", "personalized": "개인화군", None: "미배정"}
MARK = '<svg viewBox="0 0 32 32" aria-hidden="true"><path fill="currentColor" d="M7 20C7 10 14 6 26 6c0 12-6 18-15 18l-4 4-2-2 13-13-1-1z"/></svg>'
ICONS = (
    '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" aria-hidden="true"><path d="M4 20V8h4v12m3 0V4h4v16m3 0v-9h3v9"/></svg>',
    '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" aria-hidden="true"><circle cx="12" cy="8" r="4"/><path d="M4 21v-2c0-6 16-6 16 0v2"/></svg>',
)


def time_label(ms, fmt="%m/%d %H:%M"):
    return datetime.fromtimestamp(ms / 1000, KST).strftime(fmt) if ms is not None else "—"


def person_label(alias):
    return "참여자 " + alias.upper()


def link(text, query, css="link", current=False):
    href = BASE + ("?" + urlencode(query) if query else "")
    return f'<a class="{css}" href="{escape(href, quote=True)}" aria-current="{str(current).lower()}">{escape(text)}</a>'


def shell(title, content, now, active, demo, end=None):
    links = []
    for name, target, icon in zip(("전체 현황", "참여자별 기록"), (BASE, BASE+"?page=people"), ICONS):
        if end:
            target += ("&amp;" if "?" in target else "?") + "end=" + end
        selected = name == active
        links.append(f'<a class="navlink{" selected" if selected else ""}" href="{target}"'
                     + (' aria-current="page"' if selected else '') + f'>{icon}{name}</a>')
    links.append(f'<a class="navlink" href="{NOTIFICATION_DEMO}">{ICONS[1]}알림 개인화 · 합성 시연</a>')
    mode = "시연용 합성 데이터" if demo else "관리자 전용"
    body = f"""<div class="layout"><aside>
    <a class="brand" href="{BASE}"><span class="symbol">{MARK}</span>마음의 정원</a>
    <nav aria-label="주 메뉴">{''.join(links)}</nav><div class="scope">베타 운영<br>읽기 전용 분석</div>
    </aside><main><div class="meta"><span class="mode">{mode}</span>
    <span>집계 기준 {time_label(now, '%Y.%m.%d %H:%M')} KST</span></div>{content}</main></div>"""
    return document(title, body)


def document(title, body):
    return f"""<!doctype html><html lang="ko"><head><meta charset="utf-8">
    <meta name="viewport" content="width=device-width,initial-scale=1"><title>{escape(title)} · 마음의 정원</title>
    <link rel="stylesheet" href="{BASE}site.css"></head><body>{body}</body></html>"""


def metrics(items):
    return '<div class="metrics">' + ''.join(f'<div class="metric"><small>{escape(label)}</small><strong>{escape(str(number))}</strong></div>'
                                             for label, number in items) + '</div>'


def table(headers, rows, none_text):
    if not rows:
        return '<p class="empty">' + escape(none_text) + '</p>'
    head = ''.join('<th scope="col">' + escape(cell) + '</th>' for cell in headers)
    return '<div class="tablewrap"><table><thead><tr>' + head + '</tr></thead><tbody>' + ''.join(
        '<tr>' + ''.join('<td>' + cell + '</td>' for cell in row) + '</tr>' for row in rows) + '</tbody></table></div>'


def members(people, groups, end):
    rows = []
    for alias, (_, _, start) in sorted(people.items()):
        arm, basis = groups[alias]
        query = {"id": alias, **({"end": end} if end else {})}
        rows.append([link(person_label(alias), query, "pid"), ARMS[arm], escape(basis), time_label(start, "%Y.%m.%d")])
    return table(["익명 참여자", "운영 분류", "분류 근거", "무작위 배정일 (KST)"], rows, "표시할 승인된 참여자가 없습니다.")


def cohort_table(people, groups):
    rows = []
    for arm in ("personalized", "control"):
        assigned = sum(person[1] == arm for person in people.values())
        inferred = sum(person[1] is None and groups[alias][0] == arm for alias, person in people.items())
        rows.append([ARMS[arm], str(assigned + inferred), str(assigned), str(inferred)])
    return ('<section class="panel"><div class="panelhead"><h2>참여자 운영 분류</h2></div>'
            + table(["집단", "전체", "무작위 배정", "미배정에서 분류"], rows, "")
            + '<p class="note">미배정자는 기준 시각까지 개인화 사용이 확인되면 개인화군, 근거가 없으면 대조군에 표시합니다. '
              '무작위 A/B 지표는 원래 배정된 참여자로 계산합니다.</p></section>')


def overview_page(people, groups, overview, now, demo, end):
    counts, arms = overview
    retained = f'{counts["returned"]} / {counts["mature"]}' if counts["mature"] else "집계 대기"
    content = '<h1>베타 운영 현황</h1><p class="lede">동의가 확인된 참여자의 앱 이용 현황입니다.</p>'
    content += metrics([("승인된 참여자", counts["matched"]), ("연구군 배정", counts["assigned"]),
                        ("배정 정책 확인", counts["applied"]), ("직접 방문 관측 · 90일", counts["visited"])])
    content += cohort_table(people, groups)
    content += '<section class="panel"><div class="panelhead"><h2>2주차 재방문</h2><p>개별 배정일 기준</p></div>'
    content += table(["재방문 / 집계 가능", "14일 관찰 중", "업로드 유예 중", "집계 가능 중 방문 여부 불확실"],
                     [[retained, str(counts["tracking"]), str(counts["grace"]), str(counts["unknown"])]], "")
    content += '<p class="note">배정 후 7일 이상 14일 미만의 직접 방문을 셉니다. 14일 관찰과 48시간 전송 유예가 끝난 참여자 전원을 분모에 포함합니다. 전송 기록이 불충분한 경우는 불확실로 함께 표시합니다.</p></section>'
    content += '<section class="panel"><div class="panelhead"><h2>배정군별 추천 흐름</h2><p>개별 배정 후 14일 이내 관측</p></div>'
    rows = [[ARMS[arm], str(group["assigned"]), str(group["shown"]), str(group["selected"]),
             str(group["started"]), f'{group["returned"]} / {group["mature"]}' if group["mature"] else "집계 대기",
             str(group["unknown"])]
            for arm, group in arms.items()]
    content += table(["배정군", "배정", "추천 표시", "같은 활동 선택", "선택 후 시작", "2주차 재방문 / 집계 가능", "방문 여부 불확실"], rows, "")
    content += '<p class="note">기기 배정이 일치한 추천 표시 후 24시간 이내, 같은 추천의 선택·시작을 연결합니다.</p></section>'
    content += '<section class="panel"><div class="panelhead"><h2>참여자별 기록</h2><p>참여자를 선택해 이용·알림 이력을 확인하세요.</p></div>'
    return shell("전체 현황", content + members(people, groups, end) + '</section>', now, "전체 현황", demo, end)


def people_page(people, groups, now, demo, end):
    content = '<h1>참여자별 기록</h1><p class="lede">익명 참여자를 선택해 날짜별 활동과 알림을 확인하세요.</p>'
    return shell("참여자별 기록", content + cohort_table(people, groups) + '<section class="panel">' + members(people, groups, end) + '</section>', now, "참여자별 기록", demo, end)


def date_tick_indices(day_count):
    label_count = min(day_count, 8)
    if label_count < 2:
        return set(range(label_count))
    return {round(index * (day_count - 1) / (label_count - 1)) for index in range(label_count)}


def chart(days):
    series = (("visits", "visit", "방문"), ("activity_started", "start", "미션 시작"),
              ("activity_completed", "completed", "미션 완료"))
    maximum = max(1, max(count[key] for count in days.values() for key, _, _ in series))
    step = max(1, math.ceil(maximum / 4))
    top = math.ceil(maximum / step) * step
    width, height, margin = 760, 140, 40
    stride = (width - margin - 10) / len(days)
    bar = stride / 5
    parts = [f'<svg class="chart{" dense" if len(days)>14 else ""}" viewBox="0 0 {width} 170" role="img" aria-label="날짜별 앱 방문과 미션 시작·완료 건수">']
    for level in range(0, top + 1, step):
        y = height - level / top * 115
        parts.append(f'<line x1="{margin}" x2="{width}" y1="{y}" y2="{y}"/><text x="30" y="{y+4}" text-anchor="end">{level}</text>')
    detail_rows = []
    ticks = date_tick_indices(len(days))
    for i, (day, count) in enumerate(days.items()):
        x = margin + (i + .5) * stride
        stamp = day.strftime("%m/%d")
        for j, (key, color, label) in enumerate(series):
            value = count[key]
            h = value / top * 115
            parts.append(f'<rect class="{color}" x="{x+(j-1.5)*bar}" y="{height-h}" width="{bar*.84}" height="{h}"><title>{stamp} {label} {value}건</title></rect>')
        if i in ticks:
            parts.append(f'<text x="{x}" y="162" text-anchor="middle">{stamp}</text>')
        detail_rows.append([stamp] + [str(count[key]) for key, _, _ in series])
    parts.append('</svg>')
    legend = ''.join(f'<span><i class="dot {color}"></i>{label}</span>' for _, color, label in series)
    return ('<div class="legend">' + legend + '</div><div class="chartarea">' + ''.join(parts)
            + '</div><details><summary>일별 수치 표로 보기</summary>'
            + table(["날짜 (KST)", "방문", "미션 시작", "미션 완료"], detail_rows, "") + '</details>')


def paged(rows, page, query, page_key, anchor, headers, no_data):
    pages = max(1, math.ceil(len(rows) / PAGE_SIZE))
    page = min(page, pages)
    controls = []
    for text, number in (("이전", page - 1), ("다음", page + 1)):
        if 1 <= number <= pages:
            href = BASE + "?" + urlencode({**query, page_key: number}) + "#" + anchor
            controls.append(f'<a class="link" href="{escape(href, quote=True)}">{text}</a>')
    result = table(headers, rows[(page-1)*PAGE_SIZE:page*PAGE_SIZE], no_data)
    if pages > 1:
        result += f'<div class="pagination"><p>{page} / {pages}쪽</p><div>{"".join(controls)}</div></div>'
    return result


def period_choices(query, days, periods):
    return '<div class="choices">' + ''.join(link(f'최근 {n}일', {**query, "days": n}, "", n == days)
                                               for n in periods) + '</div>'


def notification_details(groups):
    rows = []
    for day, items in groups.items():
        events = [(row["posted"], "일일 알림", time_label(row.get("scheduled"), "%m.%d %H:%M:%S"), click.strftime("%m.%d %H:%M:%S") if click else "—",
                   duration_label(row["delay"]), row["status"]) for _, click, row in items["alarms"]]
        for at, mission, before in items["direct"]:
            status = "일일 알림 전 완료" if before else "완료 · 게시 시각 미확인"
            events.append((at, f"직접 수행 {mission}", "—", "—", "—", status))
        for at, kind, scheduled, clicked, lag, status in sorted(events):
            rows.append([day.strftime("%m.%d"), kind, scheduled, time_label(at, "%H:%M:%S"), clicked, lag, escape(status)])
        if not events and items["labels"]:
            rows.append([day.strftime("%m.%d"), "기타 관측", "—", "—", "—", "—", escape(" · ".join(sorted(items["labels"])))])
    return ('<details class="calendar-details"><summary>날짜별 정확한 시각과 상태 보기</summary>'
            + table(["날짜", "종류", "예약 일시", "실제 게시·수행 시각", "첫 클릭 일시", "반응 시간", "관측 내용"], rows, "이 기간에 관측된 기록이 없습니다.") + '</details>')


def notification_page(alias, data, days, demo, group):
    end = next(reversed(data["days"])).isoformat()
    query = {"page": "notification", "id": alias, "end": end}
    label = f"{person_label(alias)} · {ARMS[group[0]]}"
    groups = calendar_rows(data)
    figure = notification_figure(label, groups, demo, heading="h1")
    back = link("← 참여자 기록", {"id": alias, "days": days, "end": end})
    controls = '<div class="figure-toolbar">' + back + period_choices(query, days, (7, 14, MAX_CHART_DAYS)) + '</div>'
    return document("알림 예약 · 실제 게시 · 첫 클릭", '<main class="presentation-main">' + controls + figure
                    + notification_details(groups) + '</main>')


def notification_demo_page(groups):
    label = "합성 참여자 DEMO-01 · 주로 저녁 식사 후 19~21시에 클릭 · 12월 3일 새벽 클릭 1회"
    figure = notification_figure(label, groups, demo=True, heading="h1")
    back = link("← 참여자별 기록", {"page": "people"})
    return document("알림 개인화 · 합성 시연", '<main class="presentation-main"><div class="figure-toolbar">'
                    + back + '</div>' + figure + notification_details(groups) + '</main>')


def individual_page(alias, group, data, days, offset, alarm_offset, now, demo, end):
    title = person_label(alias)
    pinned = {"end": end} if end else {}
    query = {"id": alias, "days": days, "p": offset, "a": alarm_offset, **pinned}
    totals = data["totals"]
    content = f'<h1>{title}</h1><p class="lede">{ARMS[group[0]]} · {escape(group[1])}</p>'
    content += period_choices({"id": alias, **pinned}, days, (7, 14, MAX_CHART_DAYS, 30))
    content += metrics([("직접 방문", totals["visits"]), ("추천 표시", totals["focus_recommendation_shown"]),
                        ("미션 시작", totals["activity_started"]), ("미션 완료", totals["activity_completed"])])
    chart_query = {"page": "notification", "id": alias, "days": min(days, MAX_CHART_DAYS),
                   "end": next(reversed(data["days"])).isoformat()}
    content += ('<div class="sectiontabs"><a href="#notifications">알림 이력 ↓</a><a href="#timeline">활동 이력 ↓</a>'
                + link("알림 그래프 크게 보기", chart_query, "chart-open") + '</div>')
    calendar = calendar_rows(data)
    content += notification_figure(f"{title} · {ARMS[group[0]]}", calendar, demo) + notification_details(calendar)
    content += '<section class="panel"><div class="panelhead"><h2>일별 활동</h2><p>관측된 건수 · KST</p></div>' + chart(data["days"]) + '</section>'
    content += '<section class="panel" id="timeline"><div class="panelhead"><h2>활동 이력</h2><p>최근 순</p></div>'
    rows = [[time_label(at), label, escape(activity) or "—"] for at, label, activity in data["timeline"]]
    content += paged(rows, offset, query, "p", "timeline", ["일시 (KST)", "이용 단계", "미션"], "이 기간에 관측된 활동이 없습니다.") + '</section>'
    content += '<section class="panel" id="notifications"><div class="panelhead"><h2>알림 이력</h2><p>예약 → 실제 게시 → 첫 유효 클릭</p></div>'
    alarms = data["alarms"]
    content += '<p class="note">반응 시간은 같은 알림의 게시부터 첫 유효 클릭까지 기기에서 측정한 시간입니다. 클릭 미관측에는 아직 전송되지 않은 기록도 포함됩니다.</p>'
    rows = [["일일 실습" if r["daily"] else "그 밖의 알림", time_label(r["scheduled"]), time_label(r["posted"]), time_label(r["clicked"]),
             "—" if r["delay"] is None else f'{r["delay"]/60000:.1f}분', r["status"]] for r in alarms]
    content += paged(rows, alarm_offset, query, "a", "notifications", ["종류", "예약 (KST)", "게시 (KST)", "클릭 (KST)", "게시→클릭", "상태"], "이 기간에 관측된 알림이 없습니다.")
    return shell(title, content + '</section>', now, "참여자별 기록", demo, end)
