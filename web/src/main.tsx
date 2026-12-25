import { StrictMode, type ReactNode } from 'react'
import { createRoot } from 'react-dom/client'
import { BrowserRouter, Navigate, Route, Routes, useLocation } from 'react-router-dom'
import './index.css'
import { applyAccent, applyBackground, loadAccent, loadBackground } from './lib/theme'
import { setUpMode } from './lib/prefs'
import { setUpNative } from './lib/native'
import Colours from './student/Colours'
import Settings from './student/Settings'
import Friends from './student/Friends'
import Groups from './student/Groups'
import FreeRooms from './student/FreeRooms'
import AllFinals from './student/AllFinals'
import Group from './student/Group'
import Join from './student/Join'
import { SessionProvider, useSession } from './lib/session'
import { TeacherScope } from './lib/viewer'
import Login from './student/Login'
import { TodaySkeleton } from './student/Today'
import Lab from './student/Lab'
import Course from './student/Course'
import Setup from './student/Setup'
import EditCourses from './student/EditCourses'
import NotFound from './student/NotFound'
import AdminLogin from './admin/AdminLogin'
import ChangePassword from './admin/ChangePassword'
import AdminLayout from './admin/AdminLayout'
import AdminHome from './admin/AdminHome'
import Analytics from './admin/Analytics'
import Upload from './admin/Upload'
import FinalsAdmin from './admin/FinalsAdmin'
import Courses from './admin/Courses'
import CourseDetail from './admin/CourseDetail'
import Majors from './admin/Majors'
import Defaults from './admin/Defaults'
import Families from './admin/Families'
import Students from './admin/Students'
import StudentDetail from './admin/StudentDetail'
import Accounts from './admin/Accounts'
import Feedback from './admin/Feedback'
import Teachers from './admin/Teachers'
import TeacherChanges from './admin/TeacherChanges'
import Notes from './admin/Notes'
import Connections from './admin/Connections'
import Planner from './planner/Planner'
import TeachGate from './teacher/TeachGate'
import PickName from './teacher/PickName'
import EditClasses from './teacher/EditClasses'
import OfficeHours from './teacher/OfficeHours'
import MyChanges from './teacher/MyChanges'
import TeacherPage from './student/TeacherPage'

/** A teacher who lands on a student page goes to the teacher's version of it; anything without one, to their home. */
const TEACHER_PAGE: Record<string, string> = { '/': '/teach', '/rooms': '/teach/rooms', '/colours': '/teach/colours', '/settings': '/teach/settings' }

function StudentOnly({ children }: { children: ReactNode }) {
  const { session } = useSession()
  const location = useLocation()
  if (!session) return <TodaySkeleton />
  if (session.kind === 'admin') return <Navigate to="/admin" replace />
  // The installed app starts at "/" (and its shortcuts at "/?show=week" and "/rooms"): the query string goes along.
  if (session.kind === 'teacher') return <Navigate to={{ pathname: TEACHER_PAGE[location.pathname] ?? '/teach', search: location.pathname === '/' ? location.search : '' }} replace />
  if (session.kind !== 'student') return <Navigate to="/login" replace state={location.pathname === '/connections' ? { invite: location.hash } : null} />
  return children
}

function StaffOnly({ children, ownerOnly }: { children: ReactNode; ownerOnly?: boolean }) {
  const { session } = useSession()
  const location = useLocation()
  if (!session) return <div className="min-h-dvh bg-cream" aria-busy="true" />
  if (session.kind === 'admin' && session.mustChangePassword) return <Navigate to="/admin/password" replace />
  if (session.kind === 'teacher') return <Navigate to="/teach" replace />
  const staff = session.kind === 'admin' || session.role === 'owner'
  if (!staff) return <Navigate to={session.kind === 'student' ? '/' : '/admin/login'} replace state={{ from: location.pathname }} />
  if (ownerOnly && session.role !== 'owner') return <Navigate to="/admin" replace />
  return children
}

/** Anyone signed in: a student, a teacher, or a dashboard account (an owner follows teacher-name links too). */
function SignedIn({ children }: { children: ReactNode }) {
  const { session } = useSession()
  if (!session) return <div className="min-h-dvh bg-cream" aria-busy="true" />
  if (!session.kind) return <Navigate to="/login" replace />
  return children
}

// The saved colour theme, before the first paint.
applyAccent(loadAccent())
applyBackground(loadBackground())
setUpMode()
setUpNative()

// Keeps the app itself on the device, so the installed app opens offline (with the timetable it saved), and shows
// notifications. Production only: in development it would serve stale files.
if (import.meta.env.PROD && 'serviceWorker' in navigator) void navigator.serviceWorker.register('/sw.js').catch(() => {})

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <SessionProvider>
      <BrowserRouter>
        <Routes>
          <Route path="/login" element={<Login />} />
          {/* Home: the days and the week as one page you swipe and scroll around in. */}
          <Route path="/" element={<StudentOnly><Lab /></StudentOnly>} />
          {/* The old separate week screen: the week is part of home now, so old links and bookmarks land there. */}
          <Route path="/schedule" element={<Navigate to="/" replace />} />
          <Route path="/rep/planner" element={<Planner />} />
          {/* Where the new home was tried out; old links land on home. */}
          <Route path="/lab" element={<Navigate to="/" replace />} />
          <Route path="/course/:courseId" element={<StudentOnly><Course /></StudentOnly>} />
          <Route path="/setup" element={<StudentOnly><Setup /></StudentOnly>} />
          <Route path="/edit" element={<StudentOnly><EditCourses /></StudentOnly>} />
          <Route path="/settings" element={<StudentOnly><Settings /></StudentOnly>} />
          <Route path="/colours" element={<StudentOnly><Colours /></StudentOnly>} />
          <Route path="/connections" element={<StudentOnly><Friends /></StudentOnly>} />
          <Route path="/groups" element={<StudentOnly><Groups /></StudentOnly>} />
          <Route path="/finals" element={<StudentOnly><AllFinals /></StudentOnly>} />
          <Route path="/rooms" element={<StudentOnly><FreeRooms /></StudentOnly>} />
          <Route path="/groups/:id" element={<StudentOnly><Group /></StudentOnly>} />
          <Route path="/join/:code" element={<Join />} />
          {/* The teacher side: the same home, showing the classes a teacher teaches. */}
          <Route path="/teach" element={<TeachGate />} />
          <Route path="/teach/name" element={<TeacherScope><PickName /></TeacherScope>} />
          <Route path="/teach/classes" element={<TeacherScope><EditClasses /></TeacherScope>} />
          <Route path="/teach/office" element={<TeacherScope><OfficeHours /></TeacherScope>} />
          <Route path="/teach/changes" element={<TeacherScope><MyChanges /></TeacherScope>} />
          {/* A teacher as students see them: their office hours and this week's classes. */}
          <Route path="/teacher/:key" element={<SignedIn><TeacherPage /></SignedIn>} />
          <Route path="/teach/rooms" element={<TeacherScope><FreeRooms /></TeacherScope>} />
          <Route path="/teach/settings" element={<TeacherScope><Settings /></TeacherScope>} />
          <Route path="/teach/colours" element={<TeacherScope><Colours /></TeacherScope>} />
          <Route path="/admin/login" element={<AdminLogin />} />
          <Route path="/admin/password" element={<ChangePassword />} />
          <Route path="/admin" element={<StaffOnly><AdminLayout /></StaffOnly>}>
            <Route index element={<AdminHome />} />
            <Route path="analytics" element={<StaffOnly ownerOnly><Analytics /></StaffOnly>} />
            <Route path="upload" element={<Upload />} />
            <Route path="finals" element={<FinalsAdmin />} />
            <Route path="courses" element={<Courses />} />
            <Route path="courses/:id" element={<CourseDetail />} />
            <Route path="majors" element={<Majors />} />
            <Route path="families" element={<Families />} />
            <Route path="defaults" element={<Defaults />} />
            <Route path="students" element={<StaffOnly ownerOnly><Students /></StaffOnly>} />
            <Route path="students/:id" element={<StaffOnly ownerOnly><StudentDetail /></StaffOnly>} />
            <Route path="notes" element={<Notes />} />
            <Route path="feedback" element={<Feedback />} />
            <Route path="teachers" element={<Teachers />} />
            <Route path="teacher-changes" element={<TeacherChanges />} />
            <Route path="connections" element={<StaffOnly ownerOnly><Connections /></StaffOnly>} />
            <Route path="accounts" element={<Accounts />} />
          </Route>
          <Route path="*" element={<NotFound />} />
        </Routes>
      </BrowserRouter>
    </SessionProvider>
  </StrictMode>,
)
