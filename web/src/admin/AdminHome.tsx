import { useEffect, useState, type ReactNode } from 'react'
import { Link } from 'react-router-dom'
import { api, errorText } from '../lib/api'
import type { Semester } from '../lib/types'
import { ErrorText, Loading, Notice, Sk, cx } from '../components/ui'
import { PageTitle, shortDate, useAdmin } from './AdminLayout'

interface Stats {
  semester: Semester | null
  studentsRegistered: number
  activeNow: number
  activeToday: number
  studentsFinished: number
  courses: number
  sections: number
  needRepick: number
  sectionEditsThisWeek: number
  attention: {
    removed: { courseId: number; code: string; students: number }[]
    noRoom: { courseId: number; code: string; number: string }[]
    stuckInSetup: number
    reportedNotes?: { courseId: number; code: string; notes: number }[]
    /** Timetable names teachers picked that staff haven't approved or rejected. */
    teachersWaiting?: number
    /** Teachers with more than 5 class changes today. Nobody is stopped. */
    busyTeachers?: { id: number; name: string; changes: number }[]
    /** When the pause on first-time teacher sign-ins ends (many wrong codes), or null. */
    teacherSignInPaused?: string | null
    signInAlerts?: { title: string; body: string; createdAt: string }[]
  }
  recentUploads: { at: string; fileName: string; by: string; added: number; updated: number; removed: number }[]
}

const plural = (n: number, one: string, many = `${one}s`) => `${n} ${n === 1 ? one : many}`
const omanTime = (at: string) => new Date(at).toLocaleTimeString('en-GB', { timeZone: 'Asia/Muscat', hour: '2-digit', minute: '2-digit' })

export default function AdminHome() {
  const { semester, isOwner } = useAdmin()
  // Numbers and errors are kept with the semester they belong to, so picking another semester never shows the last
  // one's numbers under the new title, nor its old error.
  const key = semester?.id ?? 0
  const [loaded, setLoaded] = useState<{ key: number; stats: Stats } | null>(null)
  const [failed, setFailed] = useState<{ key: number; error: string } | null>(null)
  const stats = loaded?.key === key ? loaded.stats : null
  const error = failed?.key === key ? failed.error : ''
  useEffect(() => {
    // A successful poll clears an earlier error, and a late answer for the previous semester is dropped.
    let active = true
    const load = () =>
      api.get<Stats>(`/admin/stats${key ? `?semesterId=${key}` : ''}`).then(
        (s) => {
          if (!active) return
          setLoaded({ key, stats: s })
          setFailed(null)
        },
        (e) => active && setFailed({ key, error: errorText(e) }),
      )
    void load()
    // Keeps "active now" current while the page is open.
    const timer = setInterval(load, 60_000)
    return () => {
      active = false
      clearInterval(timer)
    }
    // semester too, so an edit to the same semester (publishing it, say) refetches as before.
  }, [key, semester])

  // A failed poll keeps the last numbers on screen, with the error above them.
  if (error && !stats) return <ErrorText>{error}</ErrorText>
  if (!stats)
    return (
      <div aria-busy="true" aria-label="Loading" className="flex flex-col gap-8">
        <Sk className="h-16 w-72 rounded-2xl" />
        <Sk className="h-28 rounded-2xl" />
        <Loading rows={3} />
      </div>
    )

  const shown = semester ?? stats.semester
  const live = stats.semester && shown?.id === stats.semester.id
  const numbers = [
    { value: stats.activeNow, label: 'active now' },
    { value: stats.activeToday, label: 'active today' },
    { value: stats.studentsRegistered, label: 'students signed in' },
    { value: stats.studentsFinished, label: stats.semester ? 'finished setup' : 'finished setup (nothing published)' },
    { value: stats.courses, label: `courses, ${plural(stats.sections, 'section')}` },
    { value: stats.sectionEditsThisWeek, label: 'section edits this week' },
  ]
  const { removed, noRoom, stuckInSetup, reportedNotes = [], teachersWaiting = 0, busyTeachers = [], teacherSignInPaused } = stats.attention
  const attention: { to?: string; title: string; sub: string; action: string; at?: string }[] = [
    ...(stats.attention.signInAlerts ?? []).map((alert) => ({
      title: alert.title,
      sub: alert.body,
      at: alert.createdAt,
      action: '',
    })),
    ...(teachersWaiting > 0
      ? [{ to: '/admin/teachers', title: `${plural(teachersWaiting, 'teacher')} waiting for approval`, sub: 'They picked a timetable name their email didn’t match', action: 'Review' }]
      : []),
    ...busyTeachers.map((t) => ({
      to: `/admin/teacher-changes?teacher=${t.id}`,
      title: `${t.name} made ${plural(t.changes, 'class change')} today`,
      sub: 'More than 5 in a day. Nobody is stopped; freeze them on the Teachers page if it looks wrong',
      action: 'See',
    })),
    ...(teacherSignInPaused
      ? [
          {
            title: `New teacher sign-ins are paused until ${omanTime(teacherSignInPaused)} (many wrong codes)`,
            sub: 'Teachers who already have an account can still sign in',
            action: '',
          },
        ]
      : []),
    ...reportedNotes.map((r) => ({
      to: `/admin/courses/${r.courseId}`,
      title: `${plural(r.notes, 'public note')} reported on ${r.code}`,
      sub: 'Students flagged them. Hide or delete if needed',
      action: 'Review',
    })),
    ...removed.map((r) => ({
      to: `/admin/courses/${r.courseId}`,
      title: `A ${r.code} section was removed`,
      sub: `${plural(r.students, 'student')} need${r.students === 1 ? 's' : ''} to pick again`,
      action: 'Open',
    })),
    ...(noRoom.length > 0
      ? [
          {
            to: `/admin/courses/${noRoom[0].courseId}`,
            title: `${plural(noRoom.length, 'section has', 'sections have')} no room`,
            sub:
              noRoom
                .slice(0, 6)
                .map((s) => `${s.code} ${s.number}`)
                .join(', ') + (noRoom.length > 6 ? ` and ${noRoom.length - 6} more` : ''),
            action: 'Fix',
          },
        ]
      : []),
    ...(stuckInSetup > 0
      ? [{ to: isOwner ? '/admin/students?status=pending' : undefined, title: `${plural(stuckInSetup, 'student')} stuck in setup`, sub: 'Signed in, never finished', action: 'See' }]
      : []),
  ]

  return (
    <>
      <PageTitle
        size={72}
        kicker={live && stats.semester?.publishedAt ? `Published ${shortDate(stats.semester.publishedAt)}` : shown ? (shown.publishedAt ? 'Not live' : 'Draft, not published') : 'No semester yet'}
        title={shown?.name ?? 'Welcome'}
        action={
          <Link to="/admin/upload" className="press flex h-12 items-center rounded-full bg-navy px-[22px] text-[16px] font-extrabold text-cream">
            Upload a new file
          </Link>
        }
      />
      <ErrorText>{error}</ErrorText>
      {!stats.semester && (
        <Notice>
          Students can sign in and pick their major, but they’ll wait until you{' '}
          <Link className="underline" to="/admin/upload">
            upload and publish
          </Link>{' '}
          a semester.
        </Notice>
      )}
      <dl className="grid grid-cols-2 border-t-[2.5px] border-b-[1.5px] border-t-navy border-b-navy/[0.12] lg:grid-cols-3">
        {numbers.map((n, i) => (
          <div key={i} className={cx(
              'flex flex-col-reverse gap-1.5 border-navy/[0.12] py-5',
              i % 2 ? 'max-lg:border-l-[1.5px] max-lg:pl-5' : 'max-lg:pr-5',
              i > 1 && 'max-lg:border-t-[1.5px]',
              i % 3 ? 'lg:border-l-[1.5px] lg:px-5' : 'lg:pr-5',
              i > 2 && 'lg:border-t-[1.5px]',
            )}>
            <dt className="text-[14px] font-bold text-muted">{n.label}</dt>
            <dd className="display text-[52px] leading-[0.9] tracking-[-0.04em] tabular-nums">{n.value}</dd>
          </div>
        ))}
      </dl>
      <div className="grid grid-cols-[repeat(auto-fit,minmax(min(320px,100%),1fr))] gap-10">
        <section className="flex flex-col">
          <h2 className="mb-2.5 text-[24px] font-extrabold tracking-[-0.02em]">Needs attention</h2>
          {attention.length === 0 ? (
            <p className="border-y-[1.5px] border-navy/[0.12] px-2 py-3.5 text-[16px] font-semibold text-muted">Nothing right now.</p>
          ) : (
            <div className="border-b-[1.5px] border-navy/[0.12]">
              {attention.map((a, i) => (
                <Row key={i} to={a.to} action={a.action}>
                  <span className={cx('text-[16px] font-extrabold', a.at && 'text-alert')}>{a.title}</span>
                  <span className="text-[14px] font-semibold text-muted">{a.sub}</span>
                  {a.at && <time dateTime={a.at} className="mt-1 text-[13px] font-bold text-muted tabular-nums">{omanTime(a.at)} Oman time</time>}
                </Row>
              ))}
            </div>
          )}
        </section>
        <section className="flex flex-col">
          <h2 className="mb-2.5 text-[24px] font-extrabold tracking-[-0.02em]">Recent uploads</h2>
          {stats.recentUploads.length === 0 ? (
            <p className="border-y-[1.5px] border-navy/[0.12] px-2 py-3.5 text-[16px] font-semibold text-muted">No uploads for this semester yet.</p>
          ) : (
            <div className="border-b-[1.5px] border-navy/[0.12]">
              {stats.recentUploads.map((u, i) => (
                <div key={i} className="grid grid-cols-[64px_minmax(0,1fr)_auto] items-baseline gap-3 border-t-[1.5px] border-navy/[0.12] px-2 py-3.5">
                  <span className="label text-[12px] tracking-normal">{shortDate(u.at)}</span>
                  <span className="flex min-w-0 flex-col gap-0.5">
                    <span className="text-[15px] font-extrabold [overflow-wrap:anywhere]">{u.fileName}</span>
                    <span className="text-[13px] font-semibold text-muted">by {u.by}</span>
                  </span>
                  <span className="text-[14px] font-bold">{uploadSummary(u)}</span>
                </div>
              ))}
            </div>
          )}
        </section>
      </div>
    </>
  )
}

function uploadSummary(u: Stats['recentUploads'][number]) {
  const parts = [u.added && `${u.added} added`, u.updated && `${u.updated} changed`, u.removed && `${u.removed} removed`].filter(Boolean)
  return parts.length ? parts.join(', ') : 'No changes'
}

function Row({ to, action, children }: { to?: string; action: string; children: ReactNode }) {
  const inner = (
    <>
      <span className="flex min-w-0 flex-col gap-0.5">{children}</span>
      {to && <span className="label shrink-0 text-[12px] tracking-normal">{action} →</span>}
    </>
  )
  const cls = 'flex items-center justify-between gap-4 border-t-[1.5px] border-navy/[0.12] px-2 py-3.5'
  return to ? (
    <Link to={to} className={`tint ${cls}`}>
      {inner}
    </Link>
  ) : (
    <div className={cls}>{inner}</div>
  )
}
