import { Icon } from '../components/ui'

/** Stable targets at the foot of the viewport. Only these buttons and explicit date links change pages. */
export default function SnapControls({ week, index, length, current, move, today, switchView }: {
  week: boolean; index: number; length: number; current: string
  move: (step: number) => void; today: () => void; switchView: () => void
}) {
  const unit = week ? 'week' : 'day'
  const arrow = 'grid size-12 shrink-0 place-items-center rounded-full bg-navy text-cream disabled:opacity-25 active:bg-navy-700'
  return (
    <nav aria-label="Timetable navigation" className="fixed inset-x-0 bottom-0 z-30 touch-manipulation bg-cream px-3 pb-[env(safe-area-inset-bottom)] text-navy">
      <span className="sr" aria-live="polite" aria-atomic="true">{current}</span>
      <div className="mx-auto flex h-20 max-w-[456px] items-center gap-2 border-t border-navy/20 sm:gap-3">
        <button type="button" className={arrow} aria-label={`Previous ${unit}`} disabled={index <= 0} onClick={() => move(-1)}>
          <Icon name="prev" className="size-6" />
        </button>
        <button type="button" onClick={today} className="h-12 flex-1 rounded-full border-2 border-navy text-[16px] font-extrabold active:bg-navy/10">
          Today
        </button>
        <button type="button" onClick={switchView} className="flex h-12 flex-[1.25] items-center justify-center gap-1.5 rounded-full bg-sky text-[16px] font-extrabold active:bg-ice">
          <svg aria-hidden="true" className="size-[18px]" viewBox="0 0 20 20" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinejoin="round">
            <rect x="2" y="2.5" width="16" height="15" rx="3" />
            <path d={week ? 'M2 7h16M5 11h10M5 14h7' : 'M2 7h16M7.3 7v10.5M12.7 7v10.5'} />
          </svg>
          {week ? 'Day' : 'Week'}
        </button>
        <button type="button" className={arrow} aria-label={`Next ${unit}`} disabled={index >= length - 1} onClick={() => move(1)}>
          <Icon name="next" className="size-6" />
        </button>
      </div>
    </nav>
  )
}
