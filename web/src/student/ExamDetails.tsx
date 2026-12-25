import { Button, Icon, Sheet, cx } from '../components/ui'
import { dayLabel, examDate, examKey, finished } from '../lib/finals'
import { fmtDate } from '../lib/slots'
import { DAY_SHORT, fmtRange, minutes } from '../lib/time'
import type { FinalExam } from '../lib/types'

export function ExamDetails({ exam, close }: { exam: FinalExam | null; close: () => void }) {
  return (
    <Sheet label="Exam details" open={!!exam} onClose={close}>
      {exam && <>
        <p className="label mt-2 text-xs text-muted wrap-anywhere">{exam.codes.join(' / ')}</p>
        <h2 className="display text-[34px] leading-[1] tracking-[-0.035em] wrap-anywhere">{exam.title}</h2>
        <div className="mt-1 rounded-[22px] bg-ice px-4 py-4">
          <p className="font-extrabold">{dayLabel(exam.date)}</p>
          <p className="display mt-1 text-[26px] leading-tight tracking-tight">{fmtRange(exam.start, exam.end)}</p>
          <p className="mt-1 text-sm font-semibold">Oman time · {minutes(exam.end) - minutes(exam.start)} minutes</p>
        </div>
        <dl className="divide-y divide-navy/15 text-[16px]">
          <div className="flex items-baseline justify-between gap-3 py-3">
            <dt className="label text-[11px]">Room</dt>
            <dd className="text-right font-bold wrap-anywhere">{exam.room || 'To be announced'}</dd>
          </div>
          {exam.examiner && <div className="flex items-baseline justify-between gap-3 py-3">
            <dt className="label text-[11px]">Examiner</dt>
            <dd className="text-right font-bold wrap-anywhere">{exam.examiner}</dd>
          </div>}
        </dl>
        <Button onClick={close}>Done</Button>
      </>}
    </Sheet>
  )
}

export function ExamList({ exams, onOpen, clashes, now, showDate = true }: {
  exams: FinalExam[]
  onOpen: (exam: FinalExam) => void
  clashes?: Set<FinalExam>
  now?: Date
  showDate?: boolean
}) {
  return (
    <ul className="divide-y-[1.5px] divide-navy/15">
      {exams.map(e => {
        const day = examDate(e.date)
        const past = now && finished(e, now)
        return (
          <li key={examKey(e)}>
            <button type="button" onClick={() => onOpen(e)}
              className={cx('press tint flex w-full items-center gap-3 rounded-xl py-3.5 text-left', past && 'text-muted')}>
              {showDate && (
                <time dateTime={e.date} className={cx('flex w-[54px] shrink-0 flex-col items-center rounded-2xl py-2', past ? 'bg-navy/5' : 'bg-ice')}>
                  <span className="label text-[10px] leading-none">{DAY_SHORT[day.getDay()]}</span>
                  <span className="display text-[28px] leading-none tracking-tight">{day.getDate()}</span>
                  <span className="label text-[10px] leading-none">{fmtDate(day).split(' ')[1]}</span>
                </time>
              )}
              <span className="min-w-0 flex-1 wrap-anywhere">
                {past && <span className="sr">Completed </span>}
                <span className="label block text-[11px] text-muted">{e.codes.join(' / ')}</span>
                <span className="mt-0.5 block text-[18px] leading-[1.09] font-extrabold tracking-[-0.02em]">{e.title}</span>
                <span className="mt-1 block text-[13px] leading-tight font-bold tabular-nums">
                  {fmtRange(e.start, e.end)}{e.room && ' · ' + e.room}
                </span>
                {clashes?.has(e) && <span className="mt-1 block text-[13px] font-bold text-alert">Time clash</span>}
              </span>
              <Icon name={past ? 'check' : 'back'} className={cx('size-4', !past && 'rotate-180')} />
            </button>
          </li>
        )
      })}
    </ul>
  )
}
