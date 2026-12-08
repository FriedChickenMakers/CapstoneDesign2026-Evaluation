"""Server-rendered, script-free Korean pages for the beta analytics console."""
from datetime import datetime
from html import escape
import math
from urllib.parse import urlencode

from server.analytics import KST

BASE = "/analytics/"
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


def shell(title, content, now, active, demo):
    links = []
    for name, target, icon in zip(("전체 현황", "참여자별 기록"), (BASE, BASE+"?page=people"), ICONS):
        selected = name == active
        links.append(f'<a class="navlink{" selected" if selected else ""}" href="{target}"'
                     + (' aria-current="page"' if selected else '') + f'>{icon}{name}</a>')
    mode = "시연용 합성 데이터" if demo else "관리자 전용"
    return f"""<!doctype html><html lang="ko"><head><meta charset="utf-8">
    <meta name="viewport" content="width=device-width,initial-scale=1"><title>{escape(title)} · 마음의 정원</title>
    <link rel="stylesheet" href="{BASE}site.css"></head><body><div class="layout"><aside>
    <a class="brand" href="{BASE}"><span class="symbol">{MARK}</span>마음의 정원</a>
    <nav aria-label="주 메뉴">{''.join(links)}</nav><div class="scope">베타 운영<br>읽기 전용 분석</div>
    </aside><main><div class="meta"><span class="mode">{mode}</span>
    <span>집계 기준 {time_label(now, '%Y.%m.%d %H:%M')} KST</span></div>{content}</main></div></body></html>"""


def metrics(items):
    return '<div class="metrics">' + ''.join(f'<div class="metric"><small>{escape(label)}</small><strong>{escape(str(number))}</strong></div>'
                                             for label, number in items) + '</div>'


def table(headers, rows, none_text):
    if not rows:
        return '<p class="empty">' + escape(none_text) + '</p>'
    head = ''.join('<th scope="col">' + escape(cell) + '</th>' for cell in headers)
    return '<div class="tablewrap"><table><thead><tr>' + head + '</tr></thead><tbody>' + ''.join(
        '<tr>' + ''.join('<td>' + cell + '</td>' for cell in row) + '</tr>' for row in rows) + '</tbody></table></div>'


def members(people):
    rows = []
    for alias, (_, arm, start) in sorted(people.items()):
        rows.append([link(person_label(alias), {"id": alias}, "pid"), ARMS[arm], time_label(start, "%Y.%m.%d")])
    return table(["익명 참여자", "배정", "배정일 (KST)"], rows, "표시할 승인된 참여자가 없습니다.")


def overview_page(people, overview, now, demo):
    counts, arms = overview
    retained = f'{counts["returned"]} / {counts["mature"]}' if counts["mature"] else "집계 대기"
    content = '<h1>베타 운영 현황</h1><p class="lede">동의가 확인된 참여자의 앱 이용 현황입니다.</p>'
    content += metrics([("승인된 참여자", counts["matched"]), ("연구군 배정", counts["assigned"]),
                        ("배정 정책 확인", counts["applied"]), ("직접 방문 관측 · 90일", counts["visited"])])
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
    return shell("전체 현황", content + members(people) + '</section>', now, "전체 현황", demo)


def people_page(people, now, demo):
    content = '<h1>참여자별 기록</h1><p class="lede">익명 참여자를 선택해 날짜별 활동과 알림을 확인하세요.</p>'
    return shell("참여자별 기록", content + '<section class="panel">' + members(people) + '</section>', now, "참여자별 기록", demo)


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


def alarm_chart(alarms, days):
    marks = ("scheduled", "start", "예약"), ("posted", "visit", "실제 게시"), ("clicked", "completed", "유효 클릭")
    parts = ['<svg class="chart" viewBox="0 0 760 180" role="img" aria-label="날짜별 알림 예약·게시·클릭 시각">']
    first = next(iter(days))
    width, height = 690, 120
    for hour in (0, 6, 12, 18, 24):
        y = 10 + (24-hour)*height/24
        parts.append(f'<line x1="42" x2="748" y1="{y}" y2="{y}"/><text x="34" y="{y+4}" text-anchor="end">{hour}시</text>')
    plotted = 0
    for row in alarms:
        for j, (key, color, label) in enumerate(marks):
            if row[key] is None:
                continue
            t = datetime.fromtimestamp(row[key]/1000, KST)
            index = (t.date()-first).days
            if not 0 <= index < len(days):
                continue
            x = 48 + width*(index+.5)/len(days) + (j-1)*4
            y = 10 + (24 - t.hour - t.minute / 60) * height/24
            parts.append(f'<circle cx="{x}" cy="{y}" r="3.7" class="{color}"><title>{label} {time_label(row[key])}</title></circle>')
            plotted += 1
    if not plotted:
        return ""
    ticks = date_tick_indices(len(days))
    for i, date in enumerate(days):
        if i in ticks:
            x = 48 + width*(i+.5)/len(days)
            parts.append(f'<text x="{x}" y="152" text-anchor="middle">{date:%m/%d}</text>')
    legend = ''.join(f'<span><i class="dot {color}"></i>{label}</span>' for _, color, label in marks)
    return '<div class="legend">' + legend + '</div><div class="chartarea">' + ''.join(parts) + '</svg></div>'


def individual_page(alias, person, data, days, offset, alarm_offset, now, demo):
    title = person_label(alias)
    query = {"id": alias, "days": days, "p": offset, "a": alarm_offset}
    totals = data["totals"]
    content = f'<h1>{title}</h1><p class="lede">{ARMS[person[1]]} · 익명 이용 기록</p>'
    content += '<div class="choices">' + ''.join(link(f'최근 {n}일', {"id": alias, "days": n}, "", n==days)
                                                    for n in (7, 14, 30)) + '</div>'
    content += metrics([("직접 방문", totals["visits"]), ("추천 표시", totals["focus_recommendation_shown"]),
                        ("미션 시작", totals["activity_started"]), ("미션 완료", totals["activity_completed"])])
    content += '<section class="panel"><div class="panelhead"><h2>일별 활동</h2><p>관측된 건수 · KST</p></div>' + chart(data["days"]) + '</section>'
    content += '<div class="sectiontabs"><a href="#timeline">활동 이력 ↓</a><a href="#notifications">알림 이력 ↓</a></div>'
    content += '<section class="panel" id="timeline"><div class="panelhead"><h2>활동 이력</h2><p>최근 순</p></div>'
    rows = [[time_label(at), label, escape(activity) or "—"] for at, label, activity in data["timeline"]]
    content += paged(rows, offset, query, "p", "timeline", ["일시 (KST)", "이용 단계", "미션"], "이 기간에 관측된 활동이 없습니다.") + '</section>'
    content += '<section class="panel" id="notifications"><div class="panelhead"><h2>알림 이력</h2><p>예약 → 실제 게시 → 첫 유효 클릭</p></div>'
    alarms = data["alarms"]
    delays = [r["delay"] for r in alarms if r["delay"] is not None]
    report = "—" if data["median_delay"] is None else f'{data["median_delay"]/60000:.1f}분'
    content += f'<p class="note">게시 확인 {sum(row["posted"] is not None for row in alarms)}건 · 유효 클릭 {len(delays)}건 · 반응 시간 중앙값 {report}</p>'
    content += '<p class="note">조회 기간에 Android가 게시를 수락한 알림을 집계합니다. 중앙값은 같은 알림의 유효 클릭까지 기기에서 경과한 시간입니다. 클릭 미관측에는 미전송 기록도 포함됩니다.</p>'
    content += alarm_chart(alarms, data["days"])
    rows = [[time_label(r["scheduled"]), time_label(r["posted"]), time_label(r["clicked"]),
             "—" if r["delay"] is None else f'{r["delay"]/60000:.1f}분', r["status"]] for r in alarms]
    content += paged(rows, alarm_offset, query, "a", "notifications", ["예약 (KST)", "게시 (KST)", "클릭 (KST)", "게시→클릭", "상태"], "이 기간에 관측된 알림이 없습니다.")
    return shell(title, content + '</section>', now, "참여자별 기록", demo)
