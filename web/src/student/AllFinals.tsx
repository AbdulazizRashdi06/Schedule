import { useState } from 'react'
import { Button, ErrorText, Loading, Select, TextField } from '../components/ui'
import { dayLabel, examTextKey } from '../lib/finals'
import type { FinalExam, FinalSchedule } from '../lib/types'
import { useStudentQuery } from '../lib/useStudentQuery'
import { BackButton, useBack } from './timetable'
import { ExamDetails, ExamList } from './ExamDetails'

export default function AllFinals() {
  const back = useBack()
  const { data, error, retry } = useStudentQuery<{ schedules: FinalSchedule[] }>('/me/finals')
  const [filter, setFilter] = useState('')
  const [query, setQuery] = useState('')
  const [selected, select] = useState<FinalExam | null>(null)
  const schedules = data?.schedules ?? []
  const term = examTextKey(query)
  const days = new Map<string, FinalExam[]>()
  let count = 0
  for (const schedule of schedules) {
    if (filter && String(schedule.id) !== filter) continue
    for (const exam of schedule.exams) {
      if (term && ![...exam.codes, exam.title, exam.examiner, exam.room, exam.date, dayLabel(exam.date)]
        .some(value => examTextKey(value).includes(term))) continue
      const exams = days.get(exam.date) ?? []
      exams.push(exam)
      days.set(exam.date, exams)
      count++
    }
  }
  return (
    <main className="mx-auto min-h-dvh max-w-[540px] bg-cream px-6 pt-[max(1.5rem,env(safe-area-inset-top))] pb-[max(2rem,env(safe-area-inset-bottom))] text-navy">
      <header className="flex items-center justify-between">
        <BackButton onClick={back} />
        <span className="label text-xs text-muted">University schedule</span>
      </header>
      <h1 className="display mt-5 text-[clamp(44px,14vw,64px)] leading-[.92] tracking-[-.05em]">All finals.</h1>
      {error ? (
        <div className="mt-5 flex flex-col items-start gap-4">
          <ErrorText>{error}</ErrorText>
          <Button onClick={retry}>Try again</Button>
        </div>
      ) : !data ? <Loading label="Loading finals" /> : (
        <>
          <div className="sticky top-0 z-10 -mx-1 flex flex-col gap-2 bg-cream px-1 pt-5 pb-3">
            <TextField type="search" label="Search finals" hideLabel placeholder="Search by course, code or date"
              value={query} onChange={e => setQuery(e.target.value)} />
            {schedules.length > 1 && (
              <Select aria-label="Schedule" value={filter} onChange={e => setFilter(e.target.value)}>
                <option value="">All schedules</option>
                {schedules.map(s => <option key={s.id} value={s.id}>{s.name}</option>)}
              </Select>
            )}
          </div>
          <p className="text-sm font-bold text-muted" role="status">{count} {count === 1 ? 'exam' : 'exams'} · Oman time</p>
          {count === 0 && (
            <div className="mt-5">
              <p className="font-bold">No finals match your search.</p>
              <Button className="mt-3" variant="secondary" onClick={() => { setQuery(''); setFilter('') }}>Clear filters</Button>
            </div>
          )}
          {[...days.keys()].sort().map(date => (
            <section key={date} className="mt-6">
              <h2 className="border-b-[2.5px] border-navy pb-2 text-[19px] leading-tight font-extrabold">{dayLabel(date)}</h2>
              <ExamList showDate={false} onOpen={select} exams={days.get(date)!.sort((a, b) => a.start.localeCompare(b.start) || a.title.localeCompare(b.title))} />
            </section>
          ))}
          <ExamDetails exam={selected} close={() => select(null)} />
        </>
      )}
    </main>
  )
}
