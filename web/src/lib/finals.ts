import { fmtDate, isoDate, nowMinutes } from './slots.ts'
import { DAY_LONG, minutes } from './time.ts'
import type { FinalExam } from './types'

/** The timetable importer ignores spaces and case. Hyphens identify distinct courses. */
export const examTextKey = (value: string) => value.replace(/\s/g, '').toUpperCase()
export const examDate = (iso: string) => new Date(iso + 'T00:00:00')
export const examKey = (e: FinalExam) => [e.codes.join('/'), e.date, e.start].join('|')
export const finished = (e: FinalExam, now: Date) =>
  e.date < isoDate(now) || (e.date === isoDate(now) && minutes(e.end) <= nowMinutes(now))

export function dayLabel(iso: string) {
  const date = examDate(iso)
  return DAY_LONG[date.getDay()] + ' ' + fmtDate(date) + ' ' + date.getFullYear()
}

/** Personal exams arrive sorted by date and start. Keep the exam that finishes last for nested overlaps. */
export function examClashes(exams: FinalExam[]) {
  const clashes = new Set<FinalExam>()
  let latest: FinalExam | undefined
  for (const exam of exams) {
    if (latest && latest.date === exam.date && exam.start < latest.end) {
      clashes.add(latest)
      clashes.add(exam)
    }
    if (!latest || latest.date !== exam.date || exam.end > latest.end) latest = exam
  }
  return clashes
}
