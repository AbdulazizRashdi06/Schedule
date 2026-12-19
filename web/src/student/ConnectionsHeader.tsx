import { NavLink } from 'react-router-dom'
import { cx } from '../components/ui'
import { BackButton, useBack } from './timetable'

export default function ConnectionsHeader() {
  const back = useBack('/')
  return (
    <header className="flex flex-col gap-5">
      <div className="flex items-center gap-3.5">
        <BackButton onClick={back} />
        <h1 className="display text-[clamp(32px,11vw,52px)] leading-none tracking-[-0.035em]">Connections.</h1>
      </div>
      <nav aria-label="Connections" className="grid grid-cols-2 rounded-full bg-paper p-1">
        {[['/connections', 'Friends'], ['/groups', 'Groups']].map(([path, label]) => (
          <NavLink key={path} to={path} replace className={({ isActive }) => cx('press grid h-11 place-items-center rounded-full font-extrabold', isActive ? 'bg-navy text-cream' : 'tint')}>
            {label}
          </NavLink>
        ))}
      </nav>
    </header>
  )
}
