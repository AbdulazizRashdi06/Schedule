import { Fragment, useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState, type CSSProperties, type ReactNode, type RefObject } from 'react'
import { flushSync } from 'react-dom'
import { AnimatePresence, animate, motion, useReducedMotion, useScroll, useTransform, type MotionValue } from 'motion/react'
import { useLocation, useNavigate, useSearchParams } from 'react-router-dom'
import SessionPage from './Session'
import { DAY_LONG, DAY_SHORT, fmtRange, fmtShort, fmtTime, minutes } from '../lib/time'
import { SLOTS, TYPE_NAME, addDays, blockOn, changeLine, changeTag, clashOn, fmtWeekRange, inWeek, isoDate, notesOn, nowMinutes, onDate, weekDays, weekOver, weekStart, weekTitle, type ClassType, type Session } from '../lib/slots'
import { tick } from '../lib/native'
import { Icon, Sheet, cx } from '../components/ui'
import { store } from '../lib/api'
import Today, { DayHome, FitTitle } from './Today'
import FinalsHome from './FinalsHome'
import type { HomeData } from '../lib/homeStore'
import { LabNav } from './labNav'
import { prefs } from '../lib/prefs'
import SnapLabel from './SnapLabel'
import SnapControls from './SnapControls'
import { MenuSheet } from './StudentShell'
import SlotSheet, { type SlotPreset } from './SlotSheet'
import ShareSheet from './ShareSheet'
import type { ClassChange, CustomSlot } from '../lib/types'
import { useHome, useViewer } from '../lib/viewer'
import TeachMenu from '../teacher/TeachMenu'
import ChangeSheet, { undoChanges, type ChangeDone, type ChangeRequest } from '../teacher/ChangeSheet'
import { useFreshCode } from '../teacher/FreshCode'
import { useNow } from './timetable'

/** The weeks the page reaches when the semester's teaching weeks aren't set: last week to the week after next. */
const NEAR_WEEKS = [-1, 0, 1, 2]
const WEEK_MS = 7 * 86_400_000
const DAY_MS = 86_400_000
const ROW = 86
const GAP = 8
const NUDGE = 'lab-swipe-nudge'
/** How many days from Sunday the week's label runs: through the last day shown (Saturday can be shown without Friday). */
const throughLast = (days: number[]) => days[days.length - 1] + 1

/**
 * One page's width in a strip, unrounded. clientWidth rounds to whole pixels, and on a 392.7px-wide phone that error
 * grows with every page (11px by day 42), enough to put a settled strip "between" pages.
 */
function pageWidth(el: HTMLElement) {
  const first = el.firstElementChild as HTMLElement | null
  const last = el.lastElementChild as HTMLElement | null
  // From where the pages sit, not from scrollWidth: the last page's content trails past the end of the strip while it
  // waits off to the side (see Slide), which stretched scrollWidth and put every page near the end "between" pages.
  if (!first || !last || first === last) return el.clientWidth
  return (last.offsetLeft - first.offsetLeft) / (el.childElementCount - 1)
}

/** Hides a strip's own scrollbar: the page itself is the position indicator. */
const noBar = '[scrollbar-width:none] [&::-webkit-scrollbar]:hidden'

/**
 * Mouse drags move a strip the way a finger does, so the page can be tried in a desktop browser too. A drag that turns
 * out to run along the other axis is left to the strip or page that scrolls that way. On release the strip carries on
 * with the drag's speed and the browser's snapping lands it on a page.
 */
function useMouseDrag(ref: RefObject<HTMLElement | null>, axis: 'x' | 'y', ready: boolean) {
  useEffect(() => {
    const el = ref.current
    if (!el || prefs.swipe === 'snap') return
    let down = false
    let mine = false
    let dragged = false
    let sx = 0
    let sy = 0
    let from = 0
    let last = 0
    let lastT = 0
    let v = 0
    const along = (e: PointerEvent) => (axis === 'x' ? e.clientX : e.clientY)
    const onDown = (e: PointerEvent) => {
      if (e.pointerType !== 'mouse' || e.button !== 0) return
      down = true
      mine = false
      dragged = false
      sx = e.clientX
      sy = e.clientY
      last = along(e)
      lastT = e.timeStamp
      from = axis === 'x' ? el.scrollLeft : el.scrollTop
      v = 0
    }
    const onMove = (e: PointerEvent) => {
      if (!down) return
      if (!mine) {
        const dx = Math.abs(e.clientX - sx)
        const dy = Math.abs(e.clientY - sy)
        if (Math.max(dx, dy) < 6) return
        if ((axis === 'x') !== dx > dy) {
          down = false
          return
        }
        mine = true
        dragged = true
        el.style.scrollSnapType = 'none'
        el.setPointerCapture(e.pointerId)
      }
      const p = along(e)
      const dt = Math.max(1, e.timeStamp - lastT)
      v = 0.8 * ((p - last) / dt) + 0.2 * v
      last = p
      lastT = e.timeStamp
      const to = from - (p - (axis === 'x' ? sx : sy))
      if (axis === 'x') el.scrollLeft = to
      else el.scrollTop = to
    }
    const onUp = () => {
      if (!down) return
      down = false
      if (!mine) return
      const at = axis === 'x' ? el.scrollLeft : el.scrollTop
      const moved = at - from
      const goes = Math.abs(moved) > 0 ? Math.sign(moved) : 0
      // One page per drag, like a finger: past a third of the way, or flicked, it goes on; otherwise it settles back.
      const commit = goes !== 0 && (Math.abs(moved) > step() / 3 || Math.abs(v) > 0.35)
      const target = snapPoint(from, goes, commit)
      el.scrollTo(axis === 'x' ? { left: target, behavior: 'smooth' } : { top: target, behavior: 'smooth' })
      let done = false
      const restore = () => {
        if (done) return
        done = true
        el.removeEventListener('scrollend', restore)
        // Land exactly on the page before snapping comes back, so it never rests between two.
        const now = axis === 'x' ? el.scrollLeft : el.scrollTop
        if (Math.abs(now - target) > 1) el.scrollTo(axis === 'x' ? { left: target, behavior: 'instant' } : { top: target, behavior: 'instant' })
        el.style.scrollSnapType = ''
      }
      el.addEventListener('scrollend', restore)
      setTimeout(restore, 1000)
    }
    const step = () => (axis === 'x' ? pageWidth(el) : el.clientHeight)
    /** Where a drag from `start` lands: the page it started on, or the next one in the direction it went. */
    const snapPoint = (start: number, dir: number, commit: boolean) => {
      if (axis === 'x') {
        const i = Math.round(start / pageWidth(el)) + (commit ? dir : 0)
        return Math.max(0, Math.min(el.scrollWidth - el.clientWidth, i * pageWidth(el)))
      }
      // Down the page the stops are the day and the top of the week; inside a long week it just carries on.
      const stops = [...el.querySelectorAll<HTMLElement>(':scope > section')].map((s) => s.offsetTop)
      const last = stops[stops.length - 1] ?? 0
      if (start >= last && el.scrollTop >= last) return Math.max(last, el.scrollTop - v * 220)
      const i = Math.max(0, stops.findIndex((s, k) => start < (stops[k + 1] ?? Infinity) && start >= s))
      return stops[Math.max(0, Math.min(stops.length - 1, i + (commit ? dir : 0)))]
    }
    const onClick = (e: MouseEvent) => {
      if (!dragged) return
      dragged = false
      e.preventDefault()
      e.stopPropagation()
    }
    el.addEventListener('pointerdown', onDown)
    el.addEventListener('pointermove', onMove)
    el.addEventListener('pointerup', onUp)
    el.addEventListener('pointercancel', onUp)
    el.addEventListener('click', onClick, true)
    return () => {
      el.removeEventListener('pointerdown', onDown)
      el.removeEventListener('pointermove', onMove)
      el.removeEventListener('pointerup', onUp)
      el.removeEventListener('pointercancel', onUp)
      el.removeEventListener('click', onClick, true)
    }
  }, [ref, axis, ready])
}

/**
 * A page in a sideways strip. As it slides, its content trails a little behind, shrinks a touch and fades toward the
 * edges, so the strip reads as one surface moving under your finger rather than pages swapping.
 */
/** How many pages either side of the one you're on are drawn; further ones are empty until you get near. */
const REACH = 5

/** A page too far from where you are to be seen yet: holds its place in the strip, draws nothing. */
const Far = () => <div className="w-full shrink-0 snap-start snap-always" />

function Slide({ strip, active, children }: { strip: RefObject<HTMLDivElement | null>; active: boolean; children: ReactNode }) {
  const ref = useRef<HTMLDivElement>(null)
  const { scrollXProgress } = useScroll({ container: strip, target: ref, axis: 'x', offset: ['start end', 'end start'] })
  const x = useTransform(scrollXProgress, [0, 0.5, 1], ['16%', '0%', '-16%'])
  const scale = useTransform(scrollXProgress, [0, 0.5, 1], [0.92, 1, 0.92])
  const opacity = useTransform(scrollXProgress, [0, 0.5, 1], [0.25, 1, 0.25])
  return (
    // Off-screen pages are inert: out of the tab order and hidden from screen readers, not just aria-hidden.
    <div ref={ref} inert={!active} className="w-full shrink-0 snap-start snap-always">
      <motion.div style={{ x, scale, opacity, transformOrigin: '50% 20%' }}>{children}</motion.div>
    </div>
  )
}

/** Today's bar, the longest; each step away is shorter, down to a stub. */
const longest = 30
const barLength = (steps: number) => Math.max(3, longest - steps * 6)
const BAR_GAP = 5

/**
 * Where you are along a strip, in the setup screen's progress bars. The row stands still with today (or this week) in
 * the middle as the longest bar; the further a day is from today, the shorter its bar, so the stubs at the ends say
 * how far out you can go. The bar for the page you're on fills navy, and the fill moves along as you swipe.
 */
function Bars({ strip, labels, mark, onPick, label }: { strip: RefObject<HTMLDivElement | null>; labels: string[]; mark: number; onPick: (i: number) => void; label: string }) {
  const { scrollX } = useScroll({ container: strip })
  const pos = useTransform(scrollX, (v) => v / (strip.current ? pageWidth(strip.current) : 1))
  const tick = (i: number) => <Tick key={labels[i]} i={i} pos={pos} label={labels[i]} length={barLength(Math.abs(i - mark))} onPick={() => onPick(i)} />
  // Only as many bars as can show: past about 18 steps the stubs are off the faded ends anyway.
  const before = labels.map((_, i) => i).filter((i) => i < mark && mark - i <= 18)
  const after = labels.map((_, i) => i).filter((i) => i > mark && i - mark <= 18)
  return (
    // Two equal sides around today keep it in the middle however many days lie on each side.
    <div aria-label={label} className="grid grid-cols-[1fr_auto_1fr] items-center" style={{ columnGap: BAR_GAP, width: 300 }}>
      {/* A whole semester has more days than fit: the far stubs run on past the ends and fade out there. */}
      <div className="flex justify-end overflow-hidden [mask-image:linear-gradient(to_right,transparent,black_45%)]" style={{ gap: BAR_GAP }}>
        {before.map(tick)}
      </div>
      {tick(mark)}
      <div className="flex justify-start overflow-hidden [mask-image:linear-gradient(to_left,transparent,black_45%)]" style={{ gap: BAR_GAP }}>
        {after.map(tick)}
      </div>
    </div>
  )
}

/** One bar, filling navy as you reach its page. */
function Tick({ i, pos, label, length, onPick }: { i: number; pos: MotionValue<number>; label: string; length: number; onPick: () => void }) {
  const fill = useTransform(pos, (p) => Math.max(0, 1 - Math.abs(i - p) * 1.6))
  return (
    <button type="button" aria-label={label} onClick={onPick} className="pointer-events-auto grid h-8 shrink-0 place-items-center" style={{ width: length }}>
      <span className="relative h-1.5 w-full overflow-hidden rounded-[3px] bg-navy/[0.12]">
        <motion.span className="absolute inset-0 bg-navy" style={{ opacity: fill }} />
      </span>
    </button>
  )
}

/** Strong ease-out: arrivals that start fast and settle softly. */
const EASE_OUT = [0.23, 1, 0.32, 1] as const

/**
 * "Back to today" / "Back to this week": a navy pill that floats up once you've settled somewhere else. It belongs to
 * today, so it arrives from the side today lies on, its arrow points there, and when you go back it leaves the same way,
 * as if it had gone home ahead of you.
 */
function BackPill({ show, label, dir, onBack, lift = 0 }: { show: boolean; label: string; dir: number; onBack: () => void; lift?: number }) {
  const reduce = useReducedMotion()
  // The side today is on, kept while the pill leaves (by then you're back on today and there's no side).
  const side = useRef(1)
  if (dir) side.current = dir
  const s = side.current
  const settle = { type: 'spring', visualDuration: 0.36, bounce: 0.18 } as const
  return (
    <div style={{ marginBottom: lift }} className="pointer-events-none fixed inset-x-0 bottom-[max(1.25rem,calc(env(safe-area-inset-bottom)+0.75rem))] z-30 flex justify-center">
      <AnimatePresence initial={false} mode="popLayout">
        {show && (
          <motion.button
            key={label}
            type="button"
            onClick={onBack}
            initial={reduce ? { opacity: 0 } : { opacity: 0, x: s * 32, y: 14, scale: 0.9, filter: 'blur(6px)' }}
            animate={{ opacity: 1, x: 0, y: 0, scale: 1, filter: 'blur(0px)' }}
            // Leaving is quicker than arriving, toward today.
            exit={
              reduce
                ? { opacity: 0, transition: { duration: 0.15 } }
                : { opacity: 0, x: s * 44, scale: 0.94, filter: 'blur(4px)', transition: { duration: 0.2, ease: EASE_OUT } }
            }
            // Position springs (a touch of give on landing); fades and blur ease, so they never overshoot.
            transition={{ default: settle, opacity: { duration: 0.22, ease: EASE_OUT }, filter: { duration: 0.32, ease: EASE_OUT } }}
            whileTap={{ scale: 0.95 }}
            className="label pointer-events-auto flex h-12 items-center gap-2.5 rounded-full bg-navy pr-5 pl-4 text-[12px] text-cream shadow-[0_14px_30px_-12px_rgb(11_25_87/0.6)] focus-visible:outline-offset-4"
          >
            {/* Points at today; if you jump to its other side while the pill is up, it swings round. */}
            <motion.span
              aria-hidden="true"
              className="grid place-items-center"
              initial={false}
              animate={{ rotate: s < 0 ? 180 : 0 }}
              transition={reduce ? { duration: 0 } : { type: 'spring', visualDuration: 0.32, bounce: 0.25 }}
            >
              <Icon name="arrow" className="size-[18px]" strokeWidth={2.6} />
            </motion.span>
            {label}
          </motion.button>
        )}
      </AnimatePresence>
    </div>
  )
}

/**
 * The way down to the week: its name over three chevrons that light up one after another, in a row at the foot of the
 * day. The row is part of the page, so it moves under your finger with no script in between; on a day longer than the
 * screen it stays at the bottom edge until the day has scrolled past. As the week comes up the chevrons draw apart and
 * the cue fades into it.
 */
function WeekCue({ page, days, label, onGo }: { page: RefObject<HTMLDivElement | null>; days: RefObject<HTMLElement | null>; label: string; onGo: () => void }) {
  const reduce = useReducedMotion()
  const { scrollY } = useScroll({ container: page })
  // How far the week has come up, in px: a day longer than the screen scrolls past first.
  const pull = useTransform(scrollY, (v) => Math.max(0, v - Math.max(0, (days.current?.offsetHeight ?? 0) - (page.current?.clientHeight ?? 0))))
  const opacity = useTransform(pull, [40, 220], [1, 0])
  const second = useTransform(pull, [0, 150], [0, 6])
  const third = useTransform(second, (v) => v * 2)
  return (
    <div className="pointer-events-none sticky bottom-0 z-[5] flex h-[var(--week-cue)] justify-center bg-cream before:absolute before:inset-x-0 before:bottom-full before:h-4 before:bg-linear-to-t before:from-cream before:to-cream/0">
      <motion.button
        type="button"
        onClick={onGo}
        aria-label={`${label}, show the week`}
        style={{ opacity }}
        className="label pointer-events-auto flex h-14 flex-col items-center gap-1.5 px-6 pt-1.5 text-[12px] tracking-[0.14em]"
      >
        {label}
        <span aria-hidden="true" className="flex flex-col items-center">
          {[0, second, third].map((y, i) => (
            <motion.svg
              key={i}
              viewBox="0 0 24 10"
              className={cx('h-2.5 w-6', i > 0 && '-mt-0.5')}
              style={{ y }}
              fill="none"
              stroke="currentColor"
              strokeWidth={2.8}
              strokeLinecap="round"
              strokeLinejoin="round"
              initial={{ opacity: 0.18 }}
              animate={reduce ? { opacity: 0.6 } : { opacity: [0.18, 1, 0.18] }}
              transition={{ duration: 1.5, ease: 'easeInOut', repeat: Infinity, delay: i * 0.22 }}
            >
              <path d="M4 2l8 6 8-6" />
            </motion.svg>
          ))}
        </span>
      </motion.button>
    </div>
  )
}

/** Calls `fn` once a strip has come to rest. */
function onSettle(fn: () => void) {
  let t: ReturnType<typeof setTimeout> | undefined
  return () => {
    clearTimeout(t)
    t = setTimeout(fn, 90)
  }
}

/**
 * The home page: one page you move around in, instead of pages that replace each other. Across the top, the home screen for
 * each day side by side: Today, then Tomorrow, and so on. Scroll down and the same page carries on into the week.
 * In Snap mode only the selected day or week is rendered. The buttons change the selection directly.
 */
export default function Lab() {
  const data = useHome()
  const viewer = useViewer()
  if (viewer.mode === 'student' && data.me?.setupDone && data.tt?.finals)
    return <FinalsHome key={data.tt.semester?.id} me={data.me} finals={data.tt.finals} offline={data.offline} retry={data.retry} />
  return <ClassHome data={data} />
}

function ClassHome({ data }: { data: HomeData }) {
  const snap = prefs.swipe === 'snap'
  const viewer = useViewer()
  const teacher = viewer.mode === 'teacher'
  const { me, teach, tt, sessions: all, ghosts, weeks, offline, retry, markSeen } = data
  // Own slots belong to the person: an owner viewing as a teacher has none to add or edit.
  const ownSlots = !teacher || !!teach?.personal
  const [params, setParams] = useSearchParams()
  const navigate = useNavigate()
  const location = useLocation()
  const now = useNow()
  const [menu, setMenu] = useState(false)
  const [editing, setEditing] = useState<CustomSlot | null>(null)
  const [adding, setAdding] = useState<SlotPreset | null>(null)
  // Teacher side: "+" asks which of the two to add; an extra class is a change like any other.
  const [choosing, setChoosing] = useState<SlotPreset | null>(null)
  const [changing, setChanging] = useState<ChangeRequest | null>(null)
  const [changed, setChanged] = useState<{ text: string; undo: ClassChange[] } | null>(null)
  const [changedShown, setChangedShown] = useState(false)
  // While a change is being loaded back, the session page stays on what it showed.
  const [holding, setHolding] = useState(false)
  const fresh = useFreshCode()
  const [sharing, setSharing] = useState(false)
  const page = useRef<HTMLDivElement>(null)
  const daysStrip = useRef<HTMLDivElement>(null)
  const weeksStrip = useRef<HTMLDivElement>(null)
  const weekSection = useRef<HTMLElement>(null)
  const daysSection = useRef<HTMLElement>(null)
  const lastPageTop = useRef(0)

  const todayIso = isoDate(now)
  const midnight = new Date(now.getFullYear(), now.getMonth(), now.getDate())
  // eslint-disable-next-line react-hooks/exhaustive-deps
  const weekOf = useCallback((d: Date) => Math.round((weekStart(d).getTime() - weekStart(now).getTime()) / WEEK_MS), [todayIso])

  // The whole semester, week 1 to its last week, when its teaching weeks are set; this week is always in reach.
  const sem = weeks
  const WEEKS = useMemo(() => {
    if (!sem?.week1Start || !sem.lastWeek) return NEAR_WEEKS
    const first = weekOf(new Date(`${sem.week1Start}T00:00`))
    const out = Array.from({ length: sem.lastWeek }, (_, i) => first + i)
    if (!out.includes(0)) out.push(0)
    // A class on a date outside the teaching weeks (a make-up class moved past the last week) gets its week too,
    // and so does the greyed slot of one cancelled or moved away.
    for (const x of [...all, ...ghosts]) {
      if (!x.meeting.date) continue
      const date = new Date(`${x.meeting.date}T00:00`)
      if (onDate(x, date) && !out.includes(weekOf(date))) out.push(weekOf(date))
    }
    return out.sort((a, b) => a - b)
  }, [sem?.week1Start, sem?.lastWeek, weekOf, all, ghosts])

  // Every teaching day in reach, plus today even when it's a weekend.
  const dates = useMemo(() => {
    const out: Date[] = []
    for (const o of WEEKS) {
      const start = weekStart(now, o)
      // Ghosts count for the days shown: a cancelled Friday class still has its day, to be greyed on.
      for (const d of weekDays([...inWeek(all, start), ...inWeek(ghosts, start)])) out.push(addDays(start, d))
    }
    if (!out.some((d) => isoDate(d) === todayIso)) out.push(new Date(now.getFullYear(), now.getMonth(), now.getDate()))
    return out.sort((a, b) => a.getTime() - b.getTime())
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [all, ghosts, todayIso, WEEKS])
  const todayIndex = Math.max(0, dates.findIndex((d) => isoDate(d) === todayIso))

  // The week under today, and the one "back" returns to: this week until the person's last class of it has ended, then
  // next week, which is where today's "Back on Sunday" is already looking.
  const homeWeek = WEEKS.includes(1) && weekOver(all, now) ? 1 : 0

  const [dayIndex, setDayIndex] = useState(todayIndex)
  const [week, setWeek] = useState(0)
  // Whether the week fills most of the screen (scrolled down) rather than the days.
  const [onWeek, setOnWeek] = useState(false)
  // Share sends the week you're looking at.
  const shareStart = weekStart(now, week)
  const shareSessions = inWeek(all, shareStart)
  const ready = Boolean(tt)
  // Holidays and breaks by date: weekly classes already skip them; the pages name them.
  const daysOff = useMemo(() => Object.fromEntries((tt?.daysOff ?? []).map((d) => [d.date, d.name])), [tt])

  useMouseDrag(page, 'y', ready)
  useMouseDrag(daysStrip, 'x', ready)
  useMouseDrag(weeksStrip, 'x', ready)

  // Scrolling down, the day sinks back and fades as the week comes up over it; scrolling up, the reverse.
  const { scrollYProgress: leaving } = useScroll({ container: page, target: daysSection, offset: ['start start', 'end start'] })
  const dayY = useTransform(leaving, [0, 1], ['0%', '38%'])
  const dayScale = useTransform(leaving, [0, 1], [1, 0.94])
  const { scrollYProgress: arriving } = useScroll({ container: page, target: weekSection, offset: ['start end', 'start start'] })
  // Resting on a day there is no mist over it; it gathers only as the week comes up.
  const mist = useTransform(arriving, [0, 0.45], [0, 1])

  // Once, the first time: the days give a small sideways nudge, so it's clear they slide.
  useEffect(() => {
    if (!ready || prefs.swipe === 'snap') return
    let seen = true
    try {
      seen = store.get(NUDGE) === '1'
    } catch {
      /* no storage: skip the nudge */
    }
    if (seen) return
    const t = setTimeout(() => {
      const strip = daysStrip.current
      if (!strip) return
      store.set(NUDGE, '1')
      const base = strip.scrollLeft
      strip.style.scrollSnapType = 'none'
      const move = (v: number) => {
        strip.scrollLeft = base + v
      }
      void animate(0, 64, { type: 'spring', visualDuration: 0.35, bounce: 0, onUpdate: move }).then(() =>
        animate(64, 0, { type: 'spring', visualDuration: 0.45, bounce: 0.2, onUpdate: move }).then(() => {
          strip.style.scrollSnapType = ''
        }),
      )
    }, 1100)
    return () => clearTimeout(t)
  }, [ready])

  const showDay = useCallback((i: number, behavior: ScrollBehavior) => {
    const strip = daysStrip.current
    if (strip) strip.scrollTo({ left: i * pageWidth(strip), behavior })
  }, [])
  const showWeek = useCallback((o: number, behavior: ScrollBehavior) => {
    const strip = weeksStrip.current
    if (strip) strip.scrollTo({ left: WEEKS.indexOf(o) * pageWidth(strip), behavior })
  }, [WEEKS])

  // The date and week on screen, by value: the strips are lined up from these, and the settle handlers compare with
  // them, so nothing has to run inside a state update.
  const shownIso = useRef(todayIso)
  const shownWeek = useRef(0)
  // The date that was today when the days were last lined up, so a page left open past midnight moves on to the new day.
  const shownToday = useRef(todayIso)

  /** Puts a day on screen in both strips' terms: the days on it, the week below on its week. */
  const land = useCallback(
    (i: number, dayBehavior: ScrollBehavior | null) => {
      const d = dates[i]
      if (!d) return
      if (dayBehavior) showDay(i, dayBehavior)
      shownIso.current = isoDate(d)
      setDayIndex(i)
      const o = isoDate(d) === todayIso ? homeWeek : weekOf(d)
      if (o !== shownWeek.current || dayBehavior === 'instant') {
        shownWeek.current = o
        setWeek(o)
        if (WEEKS.includes(o)) showWeek(o, 'instant')
      }
    },
    [dates, weekOf, showDay, showWeek, WEEKS, todayIso, homeWeek],
  )

  // Open on today. When the days change later (adding a slot can add a Friday, the semester's weeks can arrive), stay
  // on the date you were on rather than whatever now sits at the same position.
  // Past midnight, a student who was on today goes on to the new today (one who swiped to another day stays there).
  useLayoutEffect(() => {
    if (!ready) return
    if (shownToday.current !== todayIso) {
      if (shownIso.current === shownToday.current) shownIso.current = todayIso
      shownToday.current = todayIso
    }
    const i = dates.findIndex((d) => isoDate(d) === shownIso.current)
    land(i >= 0 ? i : todayIndex, 'instant')
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [ready, dates, todayIso])

  // When the last class of the week ends with the page open, the week under today moves on to next week. Only while
  // it's resting there out of sight: a week someone is looking at, or one they browsed to, stays put.
  const shownHome = useRef(homeWeek)
  useLayoutEffect(() => {
    if (!ready || shownHome.current === homeWeek) return
    const was = shownHome.current
    shownHome.current = homeWeek
    if (onWeek || shownIso.current !== todayIso || shownWeek.current !== was) return
    shownWeek.current = homeWeek
    setWeek(homeWeek)
    showWeek(homeWeek, 'instant')
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [ready, homeWeek])

  // The "This week" shortcut (long-press the installed app's icon) opens home scrolled down to the week, once. So does
  // "Home opens on: The week" (Menu → Settings), each time home opens, unless the address opens a session on a day.
  const openedOnWeek = useRef(false)
  const openedHome = useRef(false)
  useLayoutEffect(() => {
    if (!ready || openedOnWeek.current) return
    const asked = params.get('show') === 'week'
    const preferred = !openedHome.current && prefs.home === 'week' && !params.get('session')
    openedHome.current = true
    if (!asked && !preferred) return
    openedOnWeek.current = true
    const el = weekSection.current
    if (snap) setOnWeek(true)
    else if (el) page.current?.scrollTo({ top: el.offsetTop, behavior: 'instant' })
    if (!asked) return
    // Then out of the address, so a reload or Back behaves like plain home.
    const p = new URLSearchParams(params)
    p.delete('show')
    setParams(p, { replace: true })
  }, [ready, params, setParams, snap])

  // Moving through days keeps the week below on the same week.
  const daysSettled = useMemo(
    () =>
      onSettle(() => {
        const strip = daysStrip.current
        const i = strip ? Math.round(strip.scrollLeft / pageWidth(strip)) : -1
        // A pause during a touch isn't a settled page. Changing inert pages mid-swipe can interrupt native snapping.
        if (strip && Math.abs(strip.scrollLeft - i * pageWidth(strip)) > 2) return
        if (!strip || !dates[i] || isoDate(dates[i]) === shownIso.current) return
        tick('select')
        land(i, null)
      }),
    [dates, land],
  )
  const weeksSettled = useMemo(
    () =>
      onSettle(() => {
        const strip = weeksStrip.current
        const i = strip ? Math.round(strip.scrollLeft / pageWidth(strip)) : -1
        if (strip && Math.abs(strip.scrollLeft - i * pageWidth(strip)) > 2) return
        const o = WEEKS[i]
        if (o === undefined || o === shownWeek.current) return
        tick('select')
        shownWeek.current = o
        setWeek(o)
      }),
    [WEEKS],
  )

  // Once the week covers the day view, prepare today above it. Browsing weeks leaves it there,
  // so scrolling back up always returns to today; tapping a date still opens that specific day.
  const pageScrolled = () => {
    const top = page.current?.scrollTop ?? 0
    const boundary = (weekSection.current?.offsetTop ?? Infinity) - 1
    const enteredWeek = lastPageTop.current < boundary && top >= boundary
    lastPageTop.current = top
    // The back pill speaks for whichever half fills most of the screen.
    setOnWeek(top > boundary / 2)
    if (!enteredWeek || !ready || shownIso.current === todayIso) return
    shownIso.current = todayIso
    setDayIndex(todayIndex)
    showDay(todayIndex, 'instant')
  }

  /**
   * Back to today, or to this week. Close by, it's one ordinary glide. From far off, the strip first lands on the page
   * beside today under a brief blur, then glides that last page, so it arrives with a real slide instead of flicking
   * past pages that aren't drawn.
   */
  const reduceMotion = useReducedMotion()
  const goBack = useCallback(
    (which: 'day' | 'week') => {
      const strip = which === 'day' ? daysStrip.current : weeksStrip.current
      if (!strip) return
      const target = which === 'day' ? todayIndex : WEEKS.indexOf(homeWeek)
      const glide = () => (which === 'day' ? showDay(target, reduceMotion ? 'instant' : 'smooth') : showWeek(homeWeek, reduceMotion ? 'instant' : 'smooth'))
      tick('impact')
      const at = Math.round(strip.scrollLeft / pageWidth(strip))
      if (reduceMotion || Math.abs(at - target) <= 1) return glide()
      const near = target + Math.sign(at - target)
      // Drawn first (synchronously), so the jump never shows an empty page.
      flushSync(() => {
        if (which === 'day') land(near, null)
        else {
          shownWeek.current = WEEKS[near]
          setWeek(WEEKS[near])
        }
      })
      if (which === 'day') showDay(near, 'instant')
      else showWeek(WEEKS[near], 'instant')
      strip.animate([{ filter: 'blur(6px)', opacity: 0.55 }, { filter: 'blur(0px)', opacity: 1 }], { duration: 320, easing: `cubic-bezier(${EASE_OUT.join(',')})` })
      requestAnimationFrame(glide)
    },
    [todayIndex, WEEKS, homeWeek, showDay, showWeek, land, reduceMotion],
  )

  const toWeek = useCallback(() => {
    const el = weekSection.current
    if (el) page.current?.scrollTo({ top: el.offsetTop, behavior: 'smooth' })
  }, [])

  /** Up to a day: its page is lined up while out of sight, then the page scrolls up to it. */
  const toDay = useCallback(
    (date: Date, behavior: ScrollBehavior = 'instant') => {
      const i = dates.findIndex((d) => isoDate(d) === isoDate(date))
      if (i < 0) return
      land(i, behavior)
      if (snap) setOnWeek(false)
      else page.current?.scrollTo({ top: 0, behavior: 'smooth' })
    },
    [dates, land, snap],
  )

  /** "+ Add a slot" on a day: starts at that day's first free slot. */
  /**
   * What "+" opens with a day and time: a student's own slot; for a teacher the choice between an own slot and an
   * extra class; and for an owner viewing as a teacher (who has no own slots) the extra class straight away.
   */
  const startAdding = useCallback(
    (preset: SlotPreset) => {
      if (!teacher) setAdding(preset)
      else if (ownSlots) setChoosing(preset)
      else setChanging({ kind: 'extra', date: preset.date ?? undefined, start: preset.start, end: preset.end })
    },
    [teacher, ownSlots],
  )
  const addOn = useCallback(
    (date: Date) => {
      const taken = all.filter((s) => onDate(s, date))
      const free = SLOTS.findIndex((_, i) => !taken.some((s) => s.slot <= i && i < s.slot + s.span))
      const [start, end] = SLOTS[Math.max(0, free)]
      startAdding({ day: date.getDay(), date: isoDate(date), start, end })
    },
    [all, startAdding],
  )

  /** A class on a date opens its own session page over the lab, kept in the address so Back closes it. */
  const sessionLink = useCallback(
    (s: Session, date: Date = now) => {
      const p = new URLSearchParams()
      const pin = params.get('now')
      if (pin) p.set('now', pin)
      // A student has one section of a course, so the course names the class. A teacher can teach two sections of
      // one course, so the teacher side names the section. A greyed (cancelled or moved-away) session is named by
      // its change, and is always on its own date.
      const id = s.plannerEventId ? `p${s.plannerEventId}` : s.off && s.change ? `g${s.change.id}` : teacher ? `s${s.cls.section.id}` : s.cls.courseId
      p.set('session', `${id}.${s.off && s.meeting.date ? s.meeting.date : isoDate(date)}.${s.meeting.start}`)
      return `${viewer.home}?${p}`
    },
    [now, params, teacher, viewer.home],
  )

  const nav = useMemo(
    () => ({ day: (d: Date) => toDay(d, 'smooth'), menu: () => setMenu(true), add: addOn, edit: setEditing, session: sessionLink }),
    [toDay, addOn, sessionLink],
  )

  // The open session, from the address: course, date and start time.
  const open = useMemo(() => {
    const [id, iso, at] = (params.get('session') ?? '').split('.')
    if (!id || !iso) return null
    const [y, m, d] = iso.split('-').map(Number)
    const date = new Date(y, m - 1, d)
    const n = Number(/^[psg]/.test(id) ? id.slice(1) : id)
    // "g": a greyed session, by the change that took it off (any of its changes, for one class under several codes).
    if (id.startsWith('g')) {
      const ghost = ghosts.find((s) => (s.merged ?? [s]).some((m) => m.change?.id === n) && onDate(s, date))
      return ghost ? { s: ghost, date } : null
    }
    // "s": a section, on the teacher side. One real class under several codes answers to any of its sections, so a
    // notice about IBSM1101 opens the block led by BE1101.
    const is = (s: Session) =>
      id.startsWith('p')
        ? s.plannerEventId === n
        : !s.plannerEventId && !s.mine && !s.office && (id.startsWith('s') ? (s.merged ?? [s]).some((m) => m.cls.section.id === n) : s.cls.courseId === n)
    const onDay = all.filter((s) => is(s) && onDate(s, date))
    // The session at exactly that time first; then a greyed one there (an old reminder or "cancelled" link opens the
    // greyed lecture, not the lab of the same course that is still on); only then the day's first.
    const s = onDay.find((x) => x.meeting.start === at) ?? ghosts.find((x) => is(x) && onDate(x, date) && x.meeting.start === at) ?? onDay[0]
    return s ? { s, date } : null
  }, [params, all, ghosts])

  // What the session page shows: while a change is loading back in, what it showed before.
  const lastOpen = useRef(open)
  if (open) lastOpen.current = open
  const shown = open ?? (holding ? lastOpen.current : null)

  // Opening a class that changed counts as having seen the change (every code of it, for one class under several).
  const seenIds = open?.s.cls.changed ? (open.s.merged ?? [open.s]).filter((m) => m.cls.changed).map((m) => m.cls.section.id).join(',') : ''
  useEffect(() => {
    for (const id of seenIds.split(',').filter(Boolean)) markSeen(Number(id))
  }, [seenIds, markSeen])

  const closeSession = () => {
    if (location.key !== 'default') navigate(-1)
    else {
      const p = new URLSearchParams(params)
      p.delete('session')
      setParams(p, { replace: true })
    }
  }

  // The toast after a change leaves by itself; its Undo is there for a few seconds.
  useEffect(() => {
    if (!changedShown) return
    const t = setTimeout(() => setChangedShown(false), 7000)
    return () => clearTimeout(t)
  }, [changedShown, changed])

  /**
   * After a teacher made, edited or undid a change: load the timetable again, move the open session page to where
   * that class is now (its new time; its place on the timetable again after an undo), and say what happened.
   */
  const afterChange = async (done: ChangeDone) => {
    setHolding(true)
    await retry()
    const page = lastOpen.current
    if (params.get('session') && page) {
      const made = done.changes[0]
      const undone = done.undone
      // An extra class added from another class's page leaves that page where it is.
      const at = made ? (made.kind === 'extra' && page.s.change?.kind !== 'extra' ? undefined : (made.to ?? made.from)) : undone ? (undone.kind === 'extra' ? null : undone.from) : undefined
      const sectionId = (made ?? undone)?.sectionId
      if (at === null) closeSession()
      else if (at && sectionId) {
        const p = new URLSearchParams(params)
        p.set('session', `s${sectionId}.${at.date}.${at.start}`)
        setParams(p, { replace: true })
      }
    }
    setHolding(false)
    setChanged({ text: done.text, undo: done.changes.filter((c) => c.canUndo !== false) })
    setChangedShown(true)
  }

  const undoChanged = () => {
    const undo = changed?.undo ?? []
    if (undo.length === 0) return
    setChangedShown(false)
    fresh
      .run(() => undoChanges(undo))
      .then(
        () => void afterChange({ text: 'Undone. The class is as it was.', changes: [], undone: undo[0] }),
        (e) => {
          if (!fresh.cancelled(e)) {
            setChanged({ text: e instanceof Error ? e.message : 'That didn’t work. Try again.', undo: [] })
            setChangedShown(true)
          }
        },
      )
  }

  // Keep the navigation buttons mounted and in the same position. No horizontal
  // strip, scroll snapping, or gesture listeners participate in button navigation.
  useLayoutEffect(() => {
    if (snap && page.current) page.current.scrollTop = 0
  }, [snap, onWeek, dayIndex, week])

  const step = (direction: number) => {
    if (onWeek) {
      const target = WEEKS[WEEKS.indexOf(week) + direction]
      if (target === undefined) return
      shownWeek.current = target
      setWeek(target)
    } else land(dayIndex + direction, 'instant')
    tick('select')
  }

  const switchView = () => {
    if (!onWeek) return setOnWeek(true)
    // Return to the selected day, or its weekday in the week now being viewed.
    const inView = dates.filter(d => weekOf(d) === week)
    const day = inView.find(d => d.getDay() === dates[dayIndex]?.getDay()) ?? inView[0]
    if (day) toDay(day)
    else setOnWeek(false)
  }

  const dayPage = (d: Date, i: number) => i === todayIndex
    ? <Today active={i === dayIndex && !onWeek && !shown} />
    : <DayHome date={d} offset={Math.round((d.getTime() - midnight.getTime()) / DAY_MS)}
        sessions={all} ghosts={ghosts} dayOff={daysOff[isoDate(d)]} />
  const weekPage = (o: number) => (
    <WeekPage
      offset={o}
      now={now}
      all={all}
      ghosts={ghosts}
      title={weekTitle(o, weekStart(now, o), sem)}
      selected={dates[dayIndex]}
      onDay={toDay}
      onOpen={(s, d) => navigate(s.office ? '/teach/office' : sessionLink(s, d))}
      onAdd={startAdding}
      addLabel={teacher && !ownSlots ? 'Add an extra class' : 'Add a slot'}
      onEdit={setEditing}
      onShare={() => setSharing(true)}
      arriving={arriving}
      daysOff={daysOff}
    />
  )
  const stripClasses = cx('flex snap-x snap-mandatory overflow-x-auto overflow-y-hidden overscroll-x-contain', noBar)
  const selectedDay = dates[dayIndex] ?? dates[todayIndex]
  const snapWeekDays = () => throughLast(weekDays([...shareSessions, ...inWeek(ghosts, shareStart)]))
  return (
    <LabNav.Provider value={nav}>
      <div
        ref={page}
        onScroll={snap ? undefined : pageScrolled}
        style={{ '--week-cue': `calc(${snap ? 5 : 3.5}rem + env(safe-area-inset-bottom))` } as CSSProperties}
        className={cx('overflow-y-auto overscroll-y-contain bg-cream text-navy', noBar,
          snap ? 'snap-timetable h-[calc(100dvh-var(--week-cue))] overflow-x-hidden' : 'h-dvh snap-y snap-mandatory')}
      >
        <section ref={daysSection} hidden={snap && onWeek} className="snap-start" aria-label="Days">
          <motion.div className="relative" style={snap ? undefined : { y: dayY, scale: dayScale, transformOrigin: '50% 0%' }}>
            {!snap && ready && dates.length > 1 && (
              <div className="pointer-events-none absolute inset-x-0 top-[max(0px,calc(env(safe-area-inset-top)-0.5rem))] z-10 flex justify-center">
                <Bars
                  strip={daysStrip}
                  labels={dates.map((d) => `${DAY_LONG[d.getDay()]} ${d.getDate()} ${d.toLocaleString('en', { month: 'short' })}`)}
                  mark={todayIndex}
                  onPick={(i) => showDay(i, 'smooth')}
                  label="Days"
                />
              </div>
            )}
            {snap && ready ? (
              !onWeek && dayPage(selectedDay, dayIndex)
            ) : ready ? (
              <div ref={daysStrip} onScroll={daysSettled} className={stripClasses}>
                {dates.map((d, i) =>
                  Math.abs(i - dayIndex) > REACH ? (
                    <Far key={isoDate(d)} />
                  ) : (
                    <Slide key={isoDate(d)} strip={daysStrip} active={i === dayIndex}>
                      {dayPage(d, i)}
                    </Slide>
                  ),
                )}
              </div>
            ) : (
              <Today />
            )}
          </motion.div>
          {!snap && ready && <WeekCue page={page} days={daysSection} label={weekTitle(week, weekStart(now, week), sem)} onGo={toWeek} />}
        </section>

        <section ref={weekSection} hidden={snap && !onWeek} className={cx('relative z-10 bg-cream', !snap && 'min-h-dvh snap-start')} aria-label="Week">
          {/*
            No seam: a tall cream mist above the week swallows the day as the week rises. The day keeps its own colours
            underneath (fading it would turn the navy card and its lines grey).
          */}
          {!snap && <motion.span
            aria-hidden="true"
            style={{ opacity: mist }}
            className="pointer-events-none absolute inset-x-0 bottom-full h-[45dvh] bg-linear-to-b from-cream/0 via-cream/70 to-cream"
          />}
          {!snap && ready && (
            <div className="pointer-events-none absolute inset-x-0 top-[max(0px,calc(env(safe-area-inset-top)-0.5rem))] z-10 flex justify-center">
              <Bars strip={weeksStrip} labels={WEEKS.map((o) => weekTitle(o, weekStart(now, o), sem))} mark={WEEKS.indexOf(homeWeek)} onPick={(i) => showWeek(WEEKS[i], 'smooth')} label="Weeks" />
            </div>
          )}
          {snap && ready && onWeek && weekPage(week)}
          {!snap && ready && (
            <div ref={weeksStrip} onScroll={weeksSettled} className={stripClasses}>
              {WEEKS.map((o, j) =>
                Math.abs(j - WEEKS.indexOf(week)) > REACH ? (
                  <Far key={o} />
                ) : (
                  <Slide key={o} strip={weeksStrip} active={o === week}>
                    {weekPage(o)}
                  </Slide>
                ),
              )}
            </div>
          )}
        </section>
      </div>
      {ready && snap && !shown && (
        <SnapControls week={onWeek} index={onWeek ? WEEKS.indexOf(week) : dayIndex}
          length={onWeek ? WEEKS.length : dates.length}
          current={onWeek ? `${weekTitle(week, shareStart, sem)}, ${fmtWeekRange(shareStart, snapWeekDays())}` : selectedDay.toLocaleDateString('en-GB', { dateStyle: 'full' })}
          move={step} today={() => { toDay(dates[todayIndex]); if (page.current) page.current.scrollTop = 0 }} switchView={switchView} />
      )}
      {ready && !snap && (
        <BackPill
          show={!shown && (onWeek ? week !== homeWeek : dayIndex !== todayIndex)}
          label={onWeek ? (homeWeek === 1 ? 'Back to next week' : 'Back to this week') : 'Back to today'}
          dir={onWeek ? Math.sign(WEEKS.indexOf(homeWeek) - WEEKS.indexOf(week)) : Math.sign(todayIndex - dayIndex)}
          onBack={() => goBack(onWeek ? 'week' : 'day')}
          // Above the cue down to the week, which holds the same spot at the foot of a day.
          lift={onWeek ? 0 : 56}
        />
      )}
      {/* A session slides in from the side over the page, and back out, so where you were on the page is kept. */}
      <AnimatePresence>
        {shown && (
          <motion.div
            key="session"
            initial={snap ? false : { x: '100%' }}
            animate={snap ? undefined : { x: 0 }}
            exit={snap ? undefined : { x: '100%' }}
            transition={snap ? { duration: 0 } : { type: 'spring', visualDuration: 0.35, bounce: 0 }}
            className="page-sky fixed inset-0 z-40 overflow-y-auto overscroll-contain bg-sky shadow-[-24px_0_48px_-24px_rgb(11_25_87/0.5)]"
          >
            <SessionPage s={shown.s} date={shown.date} now={now} all={all} ghosts={ghosts} tt={tt} me={me?.universityId ?? ''} link={sessionLink} onBack={closeSession} onChanged={() => void retry()} afterChange={afterChange} weeks={weeks} viewer={viewer} teach={teach} offline={offline} />
          </motion.div>
        )}
      </AnimatePresence>
      {teacher ? <TeachMenu open={menu} onClose={() => setMenu(false)} teach={teach} /> : <MenuSheet open={menu} onClose={() => setMenu(false)} me={me} />}
      <SlotSheet
        slot={editing}
        preset={adding}
        onClose={() => {
          setEditing(null)
          setAdding(null)
        }}
        onSaved={() => void retry()}
      />
      {teacher && (
        <>
          <Sheet open={!!choosing} onClose={() => setChoosing(null)} label="Add">
            <h2 className="pt-1 text-[30px] leading-none font-extrabold tracking-[-0.03em]">Add</h2>
            <nav aria-label="Add" className="flex flex-col">
              {[
                { name: 'My own slot', hint: 'Only you see it: a meeting, research time…', go: () => setAdding(choosing) },
                { name: 'Extra class', hint: 'A class on one date. Your students see it and are told.', go: () => choosing && setChanging({ kind: 'extra', date: choosing.date ?? undefined, start: choosing.start, end: choosing.end }) },
              ].map((o) => (
                <button
                  key={o.name}
                  type="button"
                  onClick={() => {
                    o.go()
                    setChoosing(null)
                  }}
                  className="tint flex min-h-[68px] items-center justify-between gap-3 rounded-[12px] text-left"
                >
                  <span className="flex min-w-0 flex-col gap-0.5">
                    <span className="text-[22px] leading-tight font-extrabold">{o.name}</span>
                    <span className="text-[14px] font-semibold text-muted">{o.hint}</span>
                  </span>
                  <span aria-hidden="true" className="text-[18px]">→</span>
                </button>
              ))}
            </nav>
          </Sheet>
          <ChangeSheet request={changing} onClose={() => setChanging(null)} onDone={(d) => void afterChange(d)} />
          {/* What a change did, with a few seconds to take it back. */}
          <div role="status" aria-live="polite" data-shown={changedShown} className="toast fixed inset-x-4 bottom-[max(1.25rem,env(safe-area-inset-bottom))] z-[45] mx-auto flex max-w-[448px] items-center gap-3 rounded-[20px] bg-ice py-3 pr-3 pl-[18px] text-navy shadow-[0_12px_24px_-14px_rgb(11_25_87/0.5)]">
            <span className="min-w-0 flex-1 py-1 text-[15px] leading-snug font-extrabold">{changed?.text}</span>
            {changed && changed.undo.length > 0 && (
              <button type="button" onClick={undoChanged} className="press label flex h-11 shrink-0 items-center rounded-full bg-navy px-4 text-[12px] text-cream">
                Undo
              </button>
            )}
          </div>
          {fresh.step}
        </>
      )}
      {ready && (
        <ShareSheet
          open={sharing}
          onClose={() => setSharing(false)}
          input={{ sessions: shareSessions, days: weekDays(shareSessions), start: shareStart, title: weekTitle(week, shareStart, sem), range: fmtWeekRange(shareStart, throughLast(weekDays(shareSessions))) }}
        />
      )}
    </LabNav.Provider>
  )
}

/** On a cream page lectures are navy so they stand out; labs, tutorials and your own slots keep their colours. */
/** A block's colours: its fill first, then its text colour, then any edge. fillOf and inkOf read them by that order. */
const BLOCK: Record<ClassType, string> = {
  exam: 'bg-sky text-navy',
  lecture: 'bg-navy text-cream',
  lab: 'bg-ice text-navy',
  tutorial: 'bg-sky text-navy',
  mine: 'bg-paper text-navy outline-2 outline-dashed -outline-offset-2 outline-navy/50',
  office: 'bg-paper text-navy outline-2 -outline-offset-2 outline-navy',
}

const fillOf = (t: ClassType) => BLOCK[t].split(' ')[0]
const inkOf = (t: ClassType) => BLOCK[t].split(' ')[1]

const HEADLINE: Record<number, string> = { [-1]: 'Last week.', 0: 'This week.', 1: 'Next week.', 2: 'In two weeks.' }

/** Where the current time sits on the slot grid, or null outside the teaching day. */
function nowY(nowMin: number) {
  for (let i = 0; i < SLOTS.length; i++) {
    const s = minutes(SLOTS[i][0])
    const e = minutes(SLOTS[i][1])
    const top = i * (ROW + GAP)
    if (nowMin >= s && nowMin < e) return top + ((nowMin - s) / (e - s)) * ROW
    const next = i + 1 < SLOTS.length ? minutes(SLOTS[i + 1][0]) : null
    if (next !== null && nowMin >= e && nowMin < next) return top + ROW + ((nowMin - e) / (next - e)) * GAP
  }
  return null
}

/** One week on the cream page: the same label and headline as the days above it, then the grid by slot. */
function WeekPage({
  offset,
  now,
  all,
  ghosts,
  title,
  selected,
  onDay,
  onOpen,
  onAdd,
  addLabel,
  onEdit,
  onShare,
  arriving,
  daysOff,
}: {
  offset: number
  now: Date
  all: Session[]
  /** Cancelled classes and the old slots of moved ones: drawn greyed in their place. */
  ghosts: Session[]
  title: string
  selected?: Date
  onDay: (d: Date) => void
  onOpen: (s: Session, date: Date) => void
  onAdd: (preset: SlotPreset) => void
  /** What "+" adds: a slot, or for an owner viewing as a teacher an extra class. */
  addLabel: string
  onEdit: (slot: CustomSlot) => void
  onShare: () => void
  arriving: MotionValue<number>
  daysOff: Record<string, string>
}) {
  // As the week scrolls up into view its headline rises, then the days come up one after another.
  const headY = useTransform(arriving, [0.2, 0.8], [70, 0])
  const headOpacity = useTransform(arriving, [0.2, 0.7], [0, 1])
  const r0 = useTransform(arriving, [0.3, 0.75], [90, 0])
  const r1 = useTransform(arriving, [0.36, 0.8], [90, 0])
  const r2 = useTransform(arriving, [0.42, 0.85], [90, 0])
  const r3 = useTransform(arriving, [0.48, 0.9], [90, 0])
  const r4 = useTransform(arriving, [0.54, 0.95], [90, 0])
  const r5 = useTransform(arriving, [0.6, 1], [90, 0])
  const r6 = useTransform(arriving, [0.64, 1], [90, 0])
  const rise = prefs.swipe === 'snap' ? [] : [r0, r1, r2, r3, r4, r5, r6]
  const start = weekStart(now, offset)
  const weekSessions = inWeek(all, start)
  const sessions = weekSessions.filter(s => s.type !== 'exam')
  const exams = weekSessions.filter(s => s.type === 'exam')
  const off = inWeek(ghosts, start)
  // A cancelled Friday class still has its column, to be greyed in.
  const days = weekDays([...weekSessions, ...off])
  const today = offset === 0 ? now.getDay() : -1
  const nowMin = nowMinutes(now)
  const cols = `38px repeat(${days.length}, minmax(0, 1fr))`
  const lineY = today >= 0 && days.includes(today) ? nowY(nowMin) : null
  const picked = selected && isoDate(weekStart(selected)) === isoDate(start) ? selected.getDay() : -1
  const types = (['lecture', 'lab', 'tutorial', 'mine', 'office'] as ClassType[]).filter((t) => (t !== 'mine' && t !== 'office') || sessions.some((s) => s.type === t))

  return (
    <div className={cx('mx-auto flex max-w-[480px] flex-col px-4 pt-[max(1.25rem,env(safe-area-inset-top))] pb-[max(1.75rem,env(safe-area-inset-bottom))]', prefs.swipe === 'snap' ? 'min-h-full' : 'min-h-dvh')}>
      <motion.header style={prefs.swipe === 'snap' ? undefined : { y: headY, opacity: headOpacity }} className={cx('flex items-start justify-between px-2 pt-2', prefs.swipe === 'snap' ? 'gap-9' : 'gap-4')}>
        <div className="flex min-w-0 flex-1 flex-col gap-0.5">
          <p className="label text-[12px] tracking-[0.14em]">
            {title} · {fmtWeekRange(start, throughLast(days))}
          </p>
          <FitTitle>{HEADLINE[offset] ?? `${title}.`}</FitTitle>
        </div>
        {/* Same ring as the Menu button on the days above. */}
        <button
          type="button"
          onClick={onShare}
          aria-label="Share as a picture"
          className="press tint relative mt-1 grid size-12 shrink-0 place-items-center rounded-full border-[2.5px] border-navy"
        >
          <Icon name="share" className="size-[18px]" />
          {prefs.swipe === 'snap' && <SnapLabel small />}
        </button>
      </motion.header>

      {exams.length > 0 && <div className="mt-5 flex flex-col gap-2" aria-label="This week's exams">{exams.map(s => <button key={`${s.plannerEventId}-${s.meeting.date}`} type="button" onClick={() => onOpen(s, new Date(`${s.meeting.date}T12:00`))} className="press flex min-h-11 items-center justify-between gap-3 rounded-[14px] bg-sky px-3 py-2 text-left text-[13px] font-bold"><span>Exam · {DAY_SHORT[s.meeting.day]} {fmtRange(s.meeting.start, s.meeting.end)}<span className="block">{s.cls.name}</span></span><span>{s.meeting.room || 'Room TBA'}</span></button>)}</div>}
      <div className="mt-6 grid gap-x-[5px]" style={{ gridTemplateColumns: cols }}>
        <div />
        {days.map((d, c) => {
          const date = addDays(start, d)
          return (
            <motion.button
              key={d}
              style={{ y: rise[c] }}
              type="button"
              onClick={() => onDay(date)}
              className={cx(
                'press mb-2 flex h-14 flex-col items-center justify-center rounded-[14px]',
                d === today ? 'bg-navy text-cream' : 'tint',
                d === picked && d !== today && 'shadow-[inset_0_0_0_2px_var(--color-navy)]',
              )}
            >
              <span className="label text-[9px]">{DAY_SHORT[d]}</span>
              <span className="display text-[20px] leading-tight">{date.getDate()}</span>
              <span className="sr">Show {DAY_LONG[d]}</span>
            </motion.button>
          )
        })}
      </div>

      <div className="relative grid gap-x-[5px]" style={{ gridTemplateColumns: cols, gridTemplateRows: `repeat(${SLOTS.length}, ${ROW}px)`, rowGap: GAP }}>
        {SLOTS.map(([s, e], i) => (
          <div key={i} className="label flex flex-col justify-between py-1 text-[9px] leading-none tracking-[0.04em]" style={{ gridColumn: 1, gridRow: i + 1 }}>
            <span>{fmtShort(s)}</span>
            <span className="text-muted">{fmtShort(e)}</span>
          </div>
        ))}
        {days.map((d, c) => {
          const off = daysOff[isoDate(addDays(start, d))]
          return (
            <motion.div
              key={d}
              className={cx(
                'grid place-items-center overflow-hidden rounded-[14px]',
                // A day off is hatched and named down its column, so an empty day reads as a holiday, not a gap.
                off ? 'bg-[repeating-linear-gradient(135deg,color-mix(in_srgb,var(--color-navy)_7%,transparent)_0_6px,transparent_6px_12px)]' : d === today ? 'bg-navy/[0.06]' : 'bg-navy/[0.025]',
              )}
              style={{ gridColumn: c + 2, gridRow: `1 / ${SLOTS.length + 1}`, y: rise[c] }}
            >
              {off && <span className="label rotate-180 text-[10px] tracking-[0.12em] whitespace-nowrap text-navy/60 [writing-mode:vertical-rl]">Day off · {off}</span>}
            </motion.div>
          )
        })}
        {SLOTS.slice(1).map((_, i) => (
          <div key={i} className="pointer-events-none absolute right-0 left-[43px] h-px bg-navy/10" style={{ top: (i + 1) * (ROW + GAP) - GAP / 2 }} />
        ))}
        {lineY !== null && (
          <div className="pointer-events-none absolute right-0 left-[38px] z-30 h-0.5 rounded-full bg-alert" style={{ top: lineY - 1 }} aria-hidden="true">
            <span className="absolute -top-[3px] -left-1 size-2 rounded-full bg-alert" />
          </div>
        )}
        {/* Empty spots: tap to add your own slot there. */}
        {days.map((d, c) =>
          SLOTS.map(([from, to], slot) =>
            // A greyed block fills its spot, so there is nothing to tap under it.
            [...sessions, ...off].some((s) => s.meeting.day === d && s.slot <= slot && slot < s.slot + s.span) ? null : (
              <motion.button
                key={`add-${d}-${slot}`}
                type="button"
                aria-label={`${addLabel} on ${DAY_LONG[d]} at ${fmtTime(from)}`}
                onClick={() => onAdd({ day: d, date: isoDate(addDays(start, d)), start: from, end: to })}
                className="press tint group relative z-10 grid place-items-center rounded-[12px] active:bg-navy/[0.07]"
                style={{ gridColumn: c + 2, gridRow: slot + 1, y: rise[c] }}
              >
                {/* Always shown, faintly: phones have no hover to reveal it. Darker on press, hover or focus. */}
                <svg
                  viewBox="0 0 12 12"
                  aria-hidden="true"
                  className="size-3 stroke-navy/25 transition-colors group-hover:stroke-navy/60 group-focus-visible:stroke-navy/60 group-active:stroke-navy/60"
                  fill="none"
                  strokeWidth={2}
                  strokeLinecap="round"
                >
                  <path d="M6 1.5v9M1.5 6h9" />
                </svg>
              </motion.button>
            ),
          ),
        )}
        {days.map((d, c) =>
          SLOTS.map((_, slot) => {
            const cell = [...sessions, ...off].filter((s) => s.meeting.day === d && s.slot === slot)
            if (cell.length === 0) return null
            const longest = Math.max(...cell.map((s) => s.span))
            // One class that runs on after the others beside it have ended fills the column from there down, in its own
            // colour: an L around them, never under them. Not a greyed block (its hatch is see-through, and the L is
            // drawn from overlapping pieces), nor when two run equally long.
            const only = cell.filter((s) => s.span === longest)
            const wide = cell.length > 1 && only.length === 1 && !only[0].off ? cell.indexOf(only[0]) : -1
            // Where the wide block widens: just under the longest of the others.
            const under = Math.max(0, ...cell.filter((_, i) => i !== wide).map((s) => s.span * ROW + (s.span - 1) * GAP)) + 2
            return (
              <motion.div key={`${d}-${slot}`} className="relative z-20 flex min-w-0 gap-0.5" style={{ gridColumn: c + 2, gridRow: `${slot + 1} / span ${longest}`, y: rise[c] }}>
                {cell.map((s, i) => {
                  const grows = i === wide
                  // The wide block's words and dot keep to its own column, beside the shorter classes: the same column, with
                  // the same 6px padding and 2px gaps, that it would have as one of the blocks side by side.
                  const n = cell.length
                  const column: CSSProperties | undefined = grows ? { width: `calc((100% + ${12 - 2 * (n - 1)}px) / ${n} - 12px)`, marginLeft: `calc(${i} * (100% + 14px) / ${n})` } : undefined
                  const dot: CSSProperties | undefined = grows ? { right: `calc(${n - 1 - i} * (100% + 2px) / ${n} + 4px)` } : undefined
                  // The L's upright (the block's own column, top to bottom) and its foot (the full width, from `under` down).
                  const colLeft = `calc(${i} * (100% + 2px) / ${n})`
                  const colWidth = `calc((100% - ${2 * (n - 1)}px) / ${n})`
                  const live = !s.off && d === today && s.start <= nowMin && nowMin < s.end
                  // What a teacher's change did to this one session: "Cancelled", "Moved", "Room changed", "Extra class".
                  const tag = changeTag(s)
                  // One real class under several course codes (teacher side): the codes that meet this day.
                  const codes = s.merged ? blockOn(s, addDays(start, d)).map((m) => m.cls.code) : null
                  // On now (a ring), and clashing with another course (a red edge).
                  const edge = cx(live && 'ring-[2.5px] ring-navy ring-offset-2 ring-offset-cream', !s.off && clashOn(s, addDays(start, d)) && 'outline-2 -outline-offset-2 outline-alert')
                  return (
                    <Fragment key={i}>
                    {/* Holds the wide block's column among the others (padded like them, so the columns come out equal). */}
                    {grows && <span aria-hidden="true" className="flex-1 px-1.5" />}
                    <button
                      type="button"
                      onClick={() => (s.mine ? onEdit(s.mine) : onOpen(s, addDays(start, d)))}
                      // Its own length: beside a longer class that starts with it, a short one ends when it ends.
                      style={grows ? undefined : { height: s.span * ROW + (s.span - 1) * GAP }}
                      className={cx(
                        'press flex min-w-0 flex-col rounded-[12px] p-1.5 text-left',
                        // The others sit above the wide block's rectangle, so a tap on them is theirs.
                        grows ? 'absolute inset-0' : 'relative flex-1 self-start overflow-hidden',
                        wide >= 0 && !grows && 'z-10',
                        // Not happening: the day-off hatch, faded, with the code struck through.
                        s.off ? 'bg-[repeating-linear-gradient(135deg,color-mix(in_srgb,var(--color-navy)_16%,transparent)_0_6px,color-mix(in_srgb,var(--color-navy)_5%,transparent)_6px_12px)] text-navy opacity-55' : grows ? inkOf(s.type) : BLOCK[s.type],
                        !grows && edge,
                      )}
                    >
                      {/* The L: upright and foot, each with the block's fill and edge; then the two fills again, just inside,
                          to paint over the stretch of each one's edge that crosses the other. */}
                      {grows && (
                        <>
                          <span aria-hidden="true" className={cx('absolute inset-y-0 rounded-[12px]', BLOCK[s.type], edge)} style={{ left: colLeft, width: colWidth }} />
                          <span aria-hidden="true" className={cx('absolute inset-x-0 bottom-0 rounded-[12px]', BLOCK[s.type], edge)} style={{ top: under }} />
                          <span aria-hidden="true" className={cx('absolute inset-y-0.5 rounded-[10px]', fillOf(s.type))} style={{ left: `calc(${colLeft} + 2px)`, width: `calc(${colWidth} - 4px)` }} />
                          <span aria-hidden="true" className={cx('absolute inset-x-0.5 bottom-0.5 rounded-[10px]', fillOf(s.type))} style={{ top: under + 2 }} />
                        </>
                      )}
                      <span className={cx('flex min-w-0 flex-col', grows && 'relative overflow-hidden')} style={column}>
                      {codes ? (
                        <span className={cx('display flex flex-col text-[11px] leading-[1.08] tracking-[-0.03em]', s.off && 'line-through')}>
                          {codes.slice(0, codes.length > 3 ? 2 : 3).map((code) => (
                            <span key={code} className={cell.length > 1 ? 'break-all' : 'truncate'}>
                              {code}
                            </span>
                          ))}
                          {codes.length > 3 && <span>+{codes.length - 2}</span>}
                        </span>
                      ) : (
                        <span className={cx('display leading-none tracking-[-0.03em]', s.office ? 'text-[13px]' : cell.length > 1 ? 'text-[12px] break-all' : 'truncate text-[16px]', s.office && cell.length > 1 && 'text-[11px] break-all', s.off && 'line-through')}>{s.office ? (cell.length > 1 ? 'Office' : 'Office hours') : s.cls.code}</span>
                      )}
                      <span className="label mt-1 text-[9px] tracking-[0.04em]">
                        {fmtShort(s.meeting.start)}
                        {s.span > 1 && `–${fmtShort(s.meeting.end)}`}
                      </span>
                      </span>
                      {s.off ? (
                        <span className="label mt-auto text-[8px] tracking-normal">{cell.length > 1 || (days.length > 5 && s.off === 'cancelled') ? 'Off' : tag}</span>
                      ) : (
                        cell.length === 1 && <span className="mt-auto truncate text-[11px] font-semibold">{s.meeting.room}</span>
                      )}
                      <span className="sr">
                        {codes && codes.length > 3 && `, including ${codes.slice(2).join(', ')}`}
                        {s.cls.name !== s.cls.code && `, ${s.cls.name}`}, {TYPE_NAME[s.type].toLowerCase()}, {DAY_LONG[d]}
                        {prefs.timeFormat === '12' ? ` ${fmtTime(s.meeting.start)} to ${fmtTime(s.meeting.end)}` : s.span === 1 && `, ends ${fmtTime(s.meeting.end)}`}
                        {s.meeting.room && (cell.length > 1 || s.off) && `, room ${s.meeting.room}`}
                        {tag && `, ${(changeLine(s) ?? tag).toLowerCase()}`}
                        {clashOn(s, addDays(start, d)) && ', clashes with another class'}
                        {s.cls.changed && ', changed'}
                      </span>
                      {/* Changed since you last looked (dot), and has notes (square), in the block's own text colour. A
                          class a teacher moved here, re-roomed or added has a ring where the dot sits. */}
                      {!s.off && tag ? (
                        <span aria-hidden="true" style={dot} className={cx('absolute top-1 right-1 size-[7px] rounded-full border-[1.5px] border-current', s.cls.changed && 'bg-current bg-clip-content p-px')} />
                      ) : (
                        !s.off && s.cls.changed && <span style={dot} className="absolute top-1.5 right-1.5 size-1.5 rounded-full bg-current" />
                      )}
                      {notesOn(s, addDays(start, d)) > 0 && <span aria-hidden="true" className="absolute right-1.5 bottom-1.5 size-1.5 rounded-[2px] bg-current opacity-60" />}
                    </button>
                    </Fragment>
                  )
                })}
              </motion.div>
            )
          }),
        )}
      </div>

      <div className="mt-8 flex flex-wrap items-center justify-center gap-x-5 gap-y-2 border-t-[1.5px] border-navy/10 pt-5">
        {types.map((t) => (
          <span key={t} className="label flex items-center gap-2 text-[10px]">
            <span className={cx('size-3 rounded-[4px]', BLOCK[t])} />
            {TYPE_NAME[t]}
          </span>
        ))}
      </div>
    </div>
  )
}
