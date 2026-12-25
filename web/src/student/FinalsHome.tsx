import { useLayoutEffect, useRef, useState, type TouchEvent } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { Icon, cx } from '../components/ui'
import { dayLabel, examClashes, examDate, examKey, finished } from '../lib/finals'
import { prefs } from '../lib/prefs'
import { addDays, fmtDate, fmtWeekRange, isoDate, nowMinutes, weekStart } from '../lib/slots'
import { DAY_SHORT, fmtRange, fmtTime, minutes } from '../lib/time'
import type { FinalExam, Me, PersonalFinals } from '../lib/types'
import { useReducedMotion } from 'motion/react'
import { ExamDetails, ExamList } from './ExamDetails'
import { OfflineBanner } from './Today'
import { MenuSheet } from './StudentShell'
import { useNow } from './timetable'

function NextExam({ exam, now, open, clash }: { exam: FinalExam; now: Date; open: () => void; clash: boolean }) {
  const today = isoDate(now) === exam.date
  const live = today && nowMinutes(now) >= minutes(exam.start)
  const when = today ? 'Today' : isoDate(addDays(now, 1)) === exam.date ? 'Tomorrow' : dayLabel(exam.date)
  return (
    <button type="button" onClick={open}
      className="press mt-6 flex w-full flex-col rounded-[30px] bg-navy p-5 text-left text-cream wrap-anywhere">
      <span className="flex w-full items-center justify-between gap-2">
        <span className="label rounded-full bg-sky px-3 py-1.5 text-[11px] text-navy">{live ? 'In progress' : 'Next exam'}</span>
        <span className="label text-right text-[12px] text-ice">{exam.codes.join(' / ')}</span>
      </span>
      <span className="display mt-5 text-[clamp(26px,7.7vw,35px)] leading-[1.01] tracking-[-.035em]">{exam.title}</span>
      <span className="mt-5 block text-[15px] leading-tight font-bold text-ice">
        {when}{(today || when === 'Tomorrow') && ' · ' + fmtDate(examDate(exam.date))}
      </span>
      <span className="display mt-1 text-[clamp(21px,6.5vw,30px)] leading-tight tracking-[-.025em] tabular-nums">{fmtRange(exam.start, exam.end)}</span>
      <span className="mt-3.5 flex w-full items-center gap-2 border-t border-cream/25 pt-3.5 text-[15px] font-bold">
        <Icon name="pin" className="size-4 text-sky" />
        <span className="min-w-0 flex-1">{exam.room || 'Room to be announced'}</span>
        <Icon name="arrow" className="size-[18px]" />
      </span>
      {clash && <span className="mt-3 rounded-xl bg-alert-bg px-3 py-1.5 text-sm font-bold text-alert-ink">Time clash with another exam</span>}
    </button>
  )
}

function WeekGrid({ sunday, exams, all, now, open }: {
  sunday: Date; exams: FinalExam[]; all: FinalExam[]; now: Date; open: (exam: FinalExam) => void
}) {
  // Keep an exam at its real time. These sittings do not use the 90-minute class grid.
  const days = Array.from({ length: Math.max(5, ...exams.map(e => examDate(e.date).getDay() + 1)) }, (_, i) => addDays(sunday, i))
  const starts = new Set(all.map(e => e.start))
  const times = [...(starts.size > 5 ? new Set(exams.map(e => e.start)) : starts)].sort()
  if (!exams.length) return <p className="mt-8 rounded-[24px] bg-ice px-5 py-8 text-center text-xl font-extrabold">No finals for you this week.</p>
  return (
    <div className="mt-6 grid gap-1" style={{ gridTemplateColumns: '44px repeat(' + days.length + ', minmax(0, 1fr))' }}>
      <span />
      {days.map(day => (
        <div key={isoDate(day)} className={cx('flex flex-col items-center rounded-[13px] py-1.5',
          isoDate(day) === isoDate(now) && 'bg-navy text-cream')}>
          <span className="label text-[10px]">{DAY_SHORT[day.getDay()]}</span>
          <span className="display text-[21px] leading-none">{day.getDate()}</span>
        </div>
      ))}
      {times.map(start => (
        <div key={start} className="contents">
          <span className="flex flex-col justify-center font-mono text-[11px] leading-tight font-bold text-muted">
            {fmtTime(start)}
          </span>
          {days.map(day => {
            const cell = exams.filter(e => e.date === isoDate(day) && e.start === start)
            return (
              <div key={isoDate(day)} className="flex min-h-[68px] min-w-0 flex-col gap-1 rounded-[12px] bg-navy/5">
                {cell.map(exam => (
                  <button type="button" key={examKey(exam)} onClick={() => open(exam)}
                    aria-label={exam.codes.join(' / ') + ', ' + exam.title + ', ' + dayLabel(exam.date) + ', ' + fmtRange(exam.start, exam.end)}
                    className={cx('press min-h-12 flex-1 rounded-[12px] px-0.5 py-1 font-mono text-[11px] leading-tight font-extrabold wrap-anywhere',
                      finished(exam, now) ? 'bg-ice text-muted' : 'bg-sky text-navy')}>
                    {exam.codes[0]}
                  </button>
                ))}
              </div>
            )
          })}
        </div>
      ))}
    </div>
  )
}

export default function FinalsHome({ me, finals, offline, retry }: { me: Me; finals: PersonalFinals; offline: Date | null; retry: () => Promise<boolean> }) {
  const now = useNow()
  const [params, setParams] = useSearchParams()
  const [menu, setMenu] = useState(false)
  const [selected, select] = useState<string | null>(null)
  const [weekChoice, setWeekChoice] = useState<string | null>(null)
  const [showWeek, setShowWeek] = useState(false)
  const frame = useRef<HTMLElement>(null)
  const personal = useRef<HTMLElement>(null)
  const weekly = useRef<HTMLElement>(null)
  const cue = useRef<HTMLButtonElement>(null)
  const touch = useRef<{ x: number; y: number; atTop: boolean; inWeek: boolean } | null>(null)
  const reduce = useReducedMotion()
  const snap = prefs.swipe === 'snap'
  const WeekTitle = snap ? 'h1' : 'h2'
  const { exams, weeks } = finals
  const remaining = exams.filter(e => !finished(e, now))
  const past = exams.filter(e => finished(e, now))
  const next = remaining[0]
  const desired = isoDate(weekStart(next ? examDate(next.date) : now))
  const index = weeks.indexOf(weekChoice ?? desired)
  const week = index < 0 ? (desired < weeks[0] ? 0 : weeks.length - 1) : index
  const sunday = examDate(weeks[week])
  const weekExams = exams.filter(e => isoDate(weekStart(examDate(e.date))) === weeks[week])
  const clashes = examClashes(exams)
  const open = (e: FinalExam) => select(examKey(e))
  const step = (delta: number) => setWeekChoice(weeks[Math.max(0, Math.min(weeks.length - 1, week + delta))])

  useLayoutEffect(() => {
    if (snap && frame.current) frame.current.scrollTop = 0
  }, [snap, showWeek, week])
  useLayoutEffect(() => {
    if (params.get('show') !== 'week') return
    if (snap) setShowWeek(true)
    else if (frame.current && weekly.current) frame.current.scrollTop = weekly.current.offsetTop
    const rest = new URLSearchParams(params)
    rest.delete('show')
    setParams(rest, { replace: true })
  }, [params, setParams, snap])

  function go(toWeek: boolean) {
    if (snap) setShowWeek(toWeek)
    else frame.current?.scrollTo({ top: toWeek ? weekly.current?.offsetTop : 0, behavior: reduce ? 'instant' : 'smooth' })
    requestAnimationFrame(() => (toWeek ? weekly : personal).current?.focus({ preventScroll: true }))
  }
  function startSwipe(event: TouchEvent) {
    const point = event.touches[0]
    touch.current = snap || event.touches.length !== 1 || !event.currentTarget.contains(event.target as Node) ? null : {
      x: point.clientX, y: point.clientY, atTop: (frame.current?.scrollTop ?? 1) <= 0,
      inWeek: !!weekly.current?.contains(event.target as Node),
    }
  }
  function endSwipe(event: TouchEvent) {
    const initial = touch.current
    touch.current = null
    if (!initial || !event.changedTouches.length) return
    const dx = event.changedTouches[0].clientX - initial.x
    const dy = event.changedTouches[0].clientY - initial.y
    if (initial.inWeek && Math.abs(dx) > 48 && Math.abs(dx) > Math.abs(dy) * 1.5) step(dx < 0 ? 1 : -1)
    // Native scrolling goes down to Week. Also support a literal pull down from the very top.
    else if (initial.atTop && dy > 64 && dy > Math.abs(dx) * 1.5) go(true)
  }

  return <>
    <main ref={frame} onTouchStart={startSwipe} onTouchEnd={endSwipe} onTouchCancel={() => { touch.current = null }}
      onFocusCapture={e => {
        const list = e.currentTarget
        const week = weekly.current
        const target: HTMLElement = e.target
        if (!week || target.tabIndex < 0 || !target.matches(':focus-visible')) return
        if (!snap && week.contains(target) && list.scrollTop < week.offsetTop)
          list.scrollTo({ top: week.offsetTop, behavior: 'instant' })
        else if (personal.current?.contains(target)) {
          if (!snap && list.scrollTop > week.offsetTop - list.clientHeight)
            list.scrollTo({ top: week.offsetTop - list.clientHeight, behavior: 'instant' })
          // Firefox may consider a row behind the sticky week button already visible.
          requestAnimationFrame(() => {
            const button = cue.current
            if (!button || target === button || target !== document.activeElement) return
            const row = target.getBoundingClientRect()
            if (row.bottom > button.getBoundingClientRect().top || row.top < 0)
              target.scrollIntoView({ block: 'center', behavior: 'instant' })
          })
        }
      }}
      className={cx('relative h-dvh overflow-x-hidden overflow-y-auto overscroll-y-contain bg-cream text-navy', snap ? 'snap-timetable' : 'snap-y snap-mandatory')}>
      <section ref={personal} tabIndex={-1} aria-label="My finals" hidden={snap && showWeek} className="mx-auto flex min-h-dvh max-w-[480px] snap-start flex-col pt-[max(1.5rem,env(safe-area-inset-top))] outline-none">
        {offline && <OfflineBanner savedAt={offline} retry={retry} />}
        <header className="flex items-start justify-between gap-3 px-6 pt-1">
          <div>
            <p className="label text-[11px] text-muted">{DAY_SHORT[now.getDay()]} {fmtDate(now)} {now.getFullYear()}</p>
            <h1 className="display mt-1 text-[clamp(54px,17vw,76px)] leading-[.88] tracking-[-.055em]">Finals.</h1>
          </div>
          <button type="button" className="press tint label mt-1 h-12 shrink-0 rounded-full border-[2.5px] border-navy px-[18px] text-[12px]"
            aria-label="Open menu" aria-expanded={menu} onClick={() => setMenu(true)}>Menu</button>
        </header>
        <div className="px-4 pb-3 [&_:is(a,button)]:scroll-mb-[calc(5rem+env(safe-area-inset-bottom))]">
          {next ? (
            <NextExam exam={next} now={now} clash={clashes.has(next)} open={() => open(next)} />
          ) : (
            <div className="mt-6 rounded-[26px] bg-navy p-6 text-cream">
              <h2 className="display text-[32px] leading-none tracking-tight">{past.length ? 'Finals complete.' : 'No matching finals.'}</h2>
              <p className="mt-3 text-[16px] leading-snug font-semibold">{past.length
                ? 'You’ve reached the end of your published exam schedule.'
                : 'No published exam matches your selected courses yet. Check your courses or open All finals from the menu.'}</p>
              {!past.length && <Link className="mt-3 inline-flex min-h-11 items-center font-extrabold underline underline-offset-4" to="/edit">Check my courses</Link>}
            </div>
          )}
          <div className="px-2">
            {remaining.length > 1 && <>
              <h2 className="mt-6 border-b-[2.5px] border-navy pb-2 text-xl font-extrabold">Later exams</h2>
              <ExamList exams={remaining.slice(1)} onOpen={open} clashes={clashes} />
            </>}
            {past.length > 0 && <>
              <h2 className="mt-5 border-b-[2px] border-navy/25 pb-2 text-lg font-extrabold text-muted">Completed · {past.length}</h2>
              <ExamList exams={past} onOpen={open} now={now} />
            </>}
          </div>
        </div>
        <div className="sticky bottom-0 mt-auto bg-cream px-4 pb-[max(1rem,env(safe-area-inset-bottom))]">
          <button ref={cue} type="button" onClick={() => go(true)} className="press flex min-h-[54px] w-full items-center justify-between rounded-full bg-ice px-5 font-extrabold">
            Exam weeks <Icon name="arrow" className="rotate-90" />
          </button>
        </div>
      </section>
      <section ref={weekly} tabIndex={-1} hidden={snap && !showWeek} aria-label="Exam weeks"
        onKeyDown={e => {
          if (e.key === 'ArrowRight' || e.key === 'ArrowLeft') {
            e.preventDefault()
            e.currentTarget.focus({ preventScroll: true })
            step(e.key === 'ArrowRight' ? 1 : -1)
          }
        }}
        className="mx-auto min-h-dvh max-w-[480px] snap-start touch-pan-y touch-pinch-zoom px-4 pt-[max(1.25rem,env(safe-area-inset-top))] pb-[max(2rem,env(safe-area-inset-bottom))] outline-none">
        {offline && <OfflineBanner savedAt={offline} retry={retry} />}
        <div className="flex items-center justify-between gap-2 px-1">
          <button type="button" onClick={() => go(false)} className="press label flex min-h-11 items-center gap-1.5 text-[12px]">
            <Icon name="arrow" className="size-[18px] -rotate-90" /> My finals
          </button>
          <div className="flex gap-2">
            {[-1, 1].map(delta => (
              <button type="button" key={delta} onClick={() => step(delta)} disabled={!weeks[week + delta]}
                aria-label={delta < 0 ? 'Previous exam week' : 'Next exam week'}
                className="press tint grid size-12 place-items-center rounded-full border-2 border-navy disabled:opacity-30">
                <Icon name={delta < 0 ? 'prev' : 'next'} />
              </button>
            ))}
          </div>
        </div>
        <div className="mt-6 px-1" aria-live="polite" aria-atomic="true">
          <p className="label text-xs text-muted">{fmtWeekRange(sunday, 7)} · {weekExams.length} {weekExams.length === 1 ? 'exam' : 'exams'}</p>
          <WeekTitle className="display mt-1 text-[clamp(48px,14vw,64px)] leading-[.95] tracking-[-.05em]">Week {week + 1} <span className="text-[24px] tracking-tight text-muted">of {weeks.length}</span></WeekTitle>
        </div>
        <div key={weeks[week]} className={cx(!snap && !reduce && 'msg')}>
          <WeekGrid sunday={sunday} exams={weekExams} all={exams} now={now} open={open} />
          <div className="mt-5 px-1">
            <ExamList exams={weekExams} onOpen={open} clashes={clashes} now={now} />
          </div>
        </div>
      </section>
    </main>
    <MenuSheet open={menu} onClose={() => setMenu(false)} me={me} finals />
    <ExamDetails exam={exams.find(e => examKey(e) === selected) ?? null} close={() => select(null)} />
  </>
}
