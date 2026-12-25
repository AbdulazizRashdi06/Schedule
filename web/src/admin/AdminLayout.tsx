import { useCallback, useEffect, useState, type ReactNode } from 'react'
import { Link, NavLink, Outlet, useNavigate, useOutletContext } from 'react-router-dom'
import { api, store } from '../lib/api'
import { useSession } from '../lib/session'
import type { Semester } from '../lib/types'
import { campusNow, campusTime } from '../lib/slots'
import { Tag, cx } from '../components/ui'
import LogoutConfirm from '../components/LogoutConfirm'

export interface AdminCtx {
  semesters: Semester[]
  semester: Semester | null
  setSemesterId: (id: number) => void
  reloadSemesters: () => Promise<Semester[]>
  isOwner: boolean
  /** Counts the Teachers link's badge again (after approving a name, say). */
  reloadTeacherBadge: () => void
}

/** The part of /admin/stats the sidebar reads. */
interface TeacherAlerts {
  attention?: { teachersWaiting?: number; busyTeachers?: unknown[] }
}

export const useAdmin = () => useOutletContext<AdminCtx>()

/** Dashboard shell: sidebar on the left (wraps above the content on narrow screens), page on the right. */
export default function AdminLayout() {
  const { session, logout } = useSession()
  const navigate = useNavigate()
  const isOwner = session?.role === 'owner'
  const [confirmOut, setConfirmOut] = useState(false)
  const [semesters, setSemesters] = useState<Semester[]>([])
  const [semesterId, setId] = useState<number | null>(() => Number(store.get('admin-semester')) || null)

  const reloadSemesters = useCallback(async () => {
    const list = await api.get<Semester[]>('/admin/semesters')
    setSemesters(list)
    setId((id) => (list.some((s) => s.id === id) ? id : ((list.find((s) => s.isCurrent) ?? list[0])?.id ?? null)))
    return list
  }, [])

  useEffect(() => {
    reloadSemesters().catch(() => {})
  }, [reloadSemesters])

  // What staff should look at on the Teachers page: names waiting for approval, plus teachers with more than 5 class
  // changes today. RSA have no device to be alerted on, so this badge is their alert, on every dashboard page.
  const [teacherBadge, setTeacherBadge] = useState(0)
  const reloadTeacherBadge = useCallback(() => {
    api.get<TeacherAlerts>('/admin/stats').then(
      (s) => setTeacherBadge((s.attention?.teachersWaiting ?? 0) + (s.attention?.busyTeachers?.length ?? 0)),
      () => {},
    )
  }, [])
  useEffect(() => {
    reloadTeacherBadge()
    const onVisible = () => document.visibilityState === 'visible' && reloadTeacherBadge()
    document.addEventListener('visibilitychange', onVisible)
    return () => document.removeEventListener('visibilitychange', onVisible)
  }, [reloadTeacherBadge])

  const setSemesterId = (id: number) => {
    setId(id)
    store.set('admin-semester', String(id))
  }
  const semester = semesters.find((s) => s.id === semesterId) ?? null

  const link = ({ isActive }: { isActive: boolean }) =>
    cx('flex h-11 shrink-0 items-center rounded-[12px] px-3 text-[16px] whitespace-nowrap', isActive ? 'bg-navy font-extrabold text-cream' : 'tint font-bold')

  return (
    <div className="flex min-h-dvh flex-wrap bg-cream text-navy">
      <aside className="flex max-w-full flex-[1_0_220px] flex-col gap-1 border-navy/10 px-4 py-7 max-[799px]:border-b-[1.5px] min-[800px]:border-r-[1.5px]">
        <span className="label px-3 pb-4 text-[12px] tracking-[0.14em]">Classy · Staff</span>
        {semesters.length > 0 && (
          <label className="flex flex-col gap-1 px-3 pb-4">
            <span className="label text-[10px] tracking-[0.14em] text-muted">Semester</span>
            <select
              value={semesterId ?? ''}
              onChange={(e) => setSemesterId(Number(e.target.value))}
              className="field h-10 rounded-[12px] bg-paper px-2.5 text-[15px] font-bold text-navy outline-none"
            >
              {semesters.map((s) => (
                <option key={s.id} value={s.id}>
                  {s.name}
                  {s.isCurrent ? ' (live)' : s.publishedAt ? '' : ' (draft)'}
                </option>
              ))}
            </select>
          </label>
        )}
        <nav aria-label="Dashboard" className="flex min-w-0 flex-col gap-0.5 max-[799px]:flex-row max-[799px]:overflow-x-auto max-[799px]:pb-2">
          {isOwner && (
            <NavLink to="/rep/planner" className={(s) => cx(link(s), 'gap-2')}>
              <Tag>Reps only</Tag> Semester Planner
            </NavLink>
          )}
          <NavLink to="/admin" end className={link}>
            Home
          </NavLink>
          <NavLink to="/admin/upload" className={link}>
            Upload
          </NavLink>
          <NavLink to="/admin/finals" className={link}>
            Finals
          </NavLink>
          <NavLink to="/admin/courses" className={link}>
            Courses
          </NavLink>
          <NavLink to="/admin/majors" className={link}>
            Majors
          </NavLink>
          <NavLink to="/admin/families" className={link}>
            Families
          </NavLink>
          <NavLink to="/admin/defaults" className={link}>
            Defaults
          </NavLink>
          <NavLink to="/admin/notes" className={link}>
            Notes
          </NavLink>
          <NavLink to="/admin/feedback" className={link}>
            Feedback
          </NavLink>
          <NavLink to="/admin/teachers" className={(s) => cx(link(s), 'gap-2')}>
            Teachers
            {teacherBadge > 0 && (
              <span aria-label={`${teacherBadge} to look at`} className="grid h-[22px] min-w-[22px] place-items-center rounded-full bg-alert px-1.5 font-mono text-[12px] leading-none font-bold text-cream">
                {teacherBadge}
              </span>
            )}
          </NavLink>
          <NavLink to="/admin/teacher-changes" className={link}>
            Teacher changes
          </NavLink>
          {isOwner && <span className="label px-3 pt-[18px] pb-1.5 text-[10px] tracking-[0.14em] text-muted max-[799px]:hidden">Owners</span>}
          {isOwner && <NavLink to="/admin/analytics" className={link}>Analytics</NavLink>}
          {isOwner && (
            <NavLink to="/admin/students" className={link}>
              Students
            </NavLink>
          )}
          {isOwner && (
            <NavLink to="/admin/connections" className={link}>
              Connections
            </NavLink>
          )}
          <NavLink to="/admin/accounts" className={link}>
            Accounts
          </NavLink>
        </nav>
        <div className="mt-auto flex flex-col gap-1 border-t-[1.5px] border-navy/10 px-3 pt-4 max-[799px]:mt-4 max-[799px]:flex-row max-[799px]:flex-wrap max-[799px]:items-center max-[799px]:gap-x-4">
          <span className="text-[15px] font-extrabold break-all">{session?.name}</span>
          <span className="text-[13px] font-semibold text-muted">{isOwner ? 'Owner' : 'RSA'}</span>
          {session?.kind === 'student' && (
            <Link to="/" className="pt-2 text-[14px] font-bold link-hover">
              My timetable
            </Link>
          )}
          {session?.kind === 'admin' && (
            <Link to="/admin/password" className="pt-2 text-[14px] font-bold link-hover">
              Change password
            </Link>
          )}
          <button
            type="button"
            className="self-start pt-2 text-[14px] font-bold link-hover"
            onClick={() => setConfirmOut(true)}
          >
            Log out
          </button>
          <LogoutConfirm
            open={confirmOut}
            onClose={() => setConfirmOut(false)}
            onLogout={async () => {
              const wasAdmin = session?.kind === 'admin'
              await logout()
              navigate(wasAdmin ? '/admin/login' : '/login', { replace: true })
            }}
          />
        </div>
      </aside>
      <main className="flex min-w-0 flex-[999_1_560px] flex-col gap-7 px-5 py-8 sm:px-10 sm:py-9">
        <Outlet context={{ semesters, semester, setSemesterId, reloadSemesters, isOwner, reloadTeacherBadge } satisfies AdminCtx} />
      </main>
    </div>
  )
}

export function PageTitle({ title, kicker, sub, action, size = 56 }: { title: ReactNode; kicker?: ReactNode; sub?: ReactNode; action?: ReactNode; size?: number }) {
  return (
    <div className="flex flex-wrap items-end justify-between gap-4">
      <div className="flex min-w-0 flex-col gap-2">
        {kicker && <span className="label text-[12px] tracking-[0.12em]">{kicker}</span>}
        <h1 className="display leading-[0.9] tracking-[-0.05em] break-words" style={{ fontSize: size }}>
          {title}
        </h1>
        {sub && <span className="text-[16px] font-semibold text-muted">{sub}</span>}
      </div>
      {action}
    </div>
  )
}

/** Mono, uppercase table header cell. */
export function Th({ children, right }: { children?: ReactNode; right?: boolean }) {
  return (
    <th scope="col" className={cx('label px-2 py-2.5 text-[11px] tracking-[0.12em]', right ? 'text-right' : 'text-left')}>
      {children}
    </th>
  )
}

/** Filter pills: All, Needs fix, Changed… */
export function Filters<T extends string>({ value, onChange, options }: { value: T; onChange: (v: T) => void; options: [T, string][] }) {
  return (
    <div role="group" aria-label="Filter" className="flex flex-wrap gap-1.5">
      {options.map(([id, label]) => (
        <button
          key={id}
          type="button"
          aria-pressed={value === id}
          onClick={() => onChange(id)}
          className={cx('press h-12 rounded-full px-4 text-[15px] font-extrabold', value === id ? 'bg-navy text-cream' : 'shadow-[inset_0_0_0_2px_color-mix(in_srgb,var(--color-navy)_18%,transparent)]')}
        >
          {label}
        </button>
      ))}
    </div>
  )
}

/** "9 Oct" */
export const shortDate = (iso: string) => new Date(iso).toLocaleDateString('en-GB', { timeZone: 'Asia/Muscat', day: 'numeric', month: 'short' })

/** "Today 09:52", "Yesterday", "8 Oct", in Oman time. */
export function seen(iso: string | null, never = 'Never') {
  if (!iso) return never
  const d = campusTime(new Date(iso))
  const today = campusNow()
  const days = Math.round((new Date(today.toDateString()).getTime() - new Date(d.toDateString()).getTime()) / 86_400_000)
  if (days === 0) return `Today ${String(d.getHours()).padStart(2, '0')}:${String(d.getMinutes()).padStart(2, '0')}`
  if (days === 1) return 'Yesterday'
  return shortDate(iso)
}
