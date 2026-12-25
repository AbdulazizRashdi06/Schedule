import { useState } from 'react'
import { Button, Confirm, ErrorText, Modal, Notice, Tag, TextField } from '../components/ui'
import { api, errorText } from '../lib/api'
import { examTextKey } from '../lib/finals'
import { fmtRange } from '../lib/time'
import type { FinalExam } from '../lib/types'
import { Filters, PageTitle } from './AdminLayout'
import { ReviewLatest, staleEdit } from './AdminQuery'
import type { FinalsBoard, FinalsDraft } from './FinalsAdmin'

interface Review {
  reviewRevision: string | null
  problems: { row: number; message: string }[]
  warnings: string[]
  unmatched: string[]
  added: number
  changed: number
  removed: number
  differences: { before: number | null; after: number | null }[]
}
type Filter = 'all' | 'fix' | 'unmatched'

function ExamChanges({ previous, exams, changes }: { previous: FinalExam[]; exams: FinalExam[]; changes: Review['differences'] }) {
  function describe(e: FinalExam) {
    return [e.codes.join(' / '), e.title, e.date, fmtRange(e.start, e.end), e.examiner, e.room].filter(Boolean).join(' · ')
  }
  return (
    <details className="rounded-xl bg-paper p-4 text-sm font-semibold">
      <summary className="cursor-pointer font-extrabold">View individual changes</summary>
      <ul className="mt-2 max-h-72 divide-y divide-navy/15 overflow-auto" tabIndex={0} aria-label="Exam changes">
        {changes.map(({ before, after }) => (
          <li key={String(before) + '/' + after} className="space-y-1 py-3">
            <p className="label text-[11px]">{!after ? 'Removed' : (!before ? 'Added' : 'Changed') + ' · Row ' + after}</p>
            {before && <p className="text-muted"><b>Published</b> · {describe(previous[before - 1])}</p>}
            {after && <p><b>Draft</b> · {describe(exams[after - 1])}</p>}
          </li>
        ))}
      </ul>
    </details>
  )
}

function ExamEditor({ exam, close, save }: {
  exam?: FinalExam; close: () => void; save: (e: FinalExam) => void
}) {
  const title = exam ? 'Edit exam' : 'Add exam'
  return (
    <Modal open label={title} onClose={close}>
      <h2 className="display text-[32px] leading-none tracking-tight">{title}</h2>
      <form className="flex min-w-0 flex-col gap-4" onSubmit={event => {
        event.preventDefault()
        const form = new FormData(event.currentTarget)
        const field = (name: string) => String(form.get(name) ?? '').trim()
        save({
          ...exam, codes: field('codes').split(/[/,;]/).map(c => c.trim()).filter(Boolean),
          title: field('title'), date: field('date'), start: field('start'), end: field('end'),
          examiner: field('examiner'), room: field('room'),
        })
      }}>
        <div>
          <TextField label="Course codes" name="codes" required defaultValue={exam?.codes.join(' / ')} />
          <p className="mt-1 text-sm font-semibold text-muted">Separate codes for a shared exam with a slash.</p>
        </div>
        <TextField label="Course name" name="title" required maxLength={300} defaultValue={exam?.title} />
        <TextField label="Exam date" name="date" type="date" required min="2000-01-01" max="2100-12-31" defaultValue={exam?.date} />
        <div>
          <div className="grid grid-cols-2 gap-2">
            <TextField label="Start" name="start" type="time" required defaultValue={exam?.start} />
            <TextField label="End" name="end" type="time" required defaultValue={exam?.end} />
          </div>
          <p className="mt-1 text-sm font-semibold text-muted">Use Oman time.</p>
        </div>
        <TextField label="Examiner (optional)" name="examiner" maxLength={200} defaultValue={exam?.examiner} />
        <TextField label="Room (optional)" name="room" maxLength={120} defaultValue={exam?.room} />
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" variant="secondary" onClick={close}>Cancel</Button>
          <Button type="submit">Save exam</Button>
        </div>
      </form>
    </Modal>
  )
}

export default function FinalsReview({ path, board, semester, initial, cancel, saved, reload }: {
  path: string
  board: FinalsBoard
  semester: string
  initial: FinalsDraft
  cancel: () => void
  saved: (board: FinalsBoard, message: string) => void
  reload: () => void
}) {
  const [name, setName] = useState(initial.name)
  const [exams, setExams] = useState(initial.exams)
  const [editing, edit] = useState<number | null>(null)
  const [removing, remove] = useState<number | null>(null)
  const [review, setReview] = useState<Review>()
  const [error, setError] = useState('')
  const [stale, setStale] = useState(false)
  const [busy, setBusy] = useState(false)
  const [query, setQuery] = useState('')
  const [filter, setFilter] = useState<Filter>('all')
  const previous = board.schedules.find(s => s.id === initial.id)
  const known = new Set(board.courseCodes.map(examTextKey))
  const term = examTextKey(query)
  const problems = new Map<number, string[]>()
  for (const { row, message } of review?.problems ?? []) {
    const messages = problems.get(row) ?? []
    messages.push(message)
    problems.set(row, messages)
  }
  const rows = exams.map((exam, i) => {
    const missing = exam.codes.filter(c => !known.has(examTextKey(c)))
    const issues = problems.get(i + 1) ?? []
    const fix = issues.length || !exam.codes.length || !exam.title || !exam.date || !exam.start || !exam.end || exam.end <= exam.start
    return { i, exam, missing, issues, fix }
  })
  const visible = rows.filter(({ i, exam, fix, missing }) =>
    (filter === 'all' || (filter === 'fix' ? fix : missing.length)) &&
    (!term || String(i + 1) === term || [...exam.codes, exam.title, exam.examiner, exam.room, exam.date].some(s => examTextKey(s).includes(term))))
  const ready = !!review?.reviewRevision
  function update(next: FinalExam[]) {
    setExams(next)
    setReview(undefined)
    if (!stale) setError('')
  }

  async function submit() {
    setBusy(true)
    setError('')
    const draft = { revision: board.revision, id: initial.id, name, exams }
    try {
      if (review?.reviewRevision) {
        const result = await api.post<FinalsBoard>(path + '/publish', { ...draft, reviewRevision: review.reviewRevision })
        saved(result, result.enabled ? 'Schedule published. Students can see the changes.' : 'Schedule published. Finals Mode is off.')
      } else {
        const check = await api.post<Review>(path + '/review', draft)
        setReview(check)
        setQuery('')
        setFilter(check.problems.some(p => p.row) ? 'fix' : 'all')
      }
    } catch (e) {
      setError(errorText(e))
      setStale(staleEdit(e))
    } finally {
      setBusy(false)
      window.scrollTo({ top: 0, behavior: 'instant' })
    }
  }

  return (
    <>
      <PageTitle title="Review finals." kicker={semester}
        sub={initial.id ? 'Changes replace only this schedule when published.' : 'Check the extracted exams before publishing a new schedule.'}
        action={initial.source && <a className="font-extrabold underline underline-offset-4" href={initial.source} target="_blank" rel="noopener noreferrer">Open source PDF ↗</a>} />
      <TextField label="Schedule name" maxLength={100} value={name} disabled={busy} onChange={e => {
        setName(e.target.value)
        setReview(undefined)
      }} />
      {!!initial.warnings.length && <div className="max-h-40 space-y-2 overflow-auto">
        {initial.warnings.map((warning, i) => <Notice key={i}>{warning}</Notice>)}
      </div>}
      {review && <section aria-label="Review results" className="space-y-3 wrap-anywhere">
        {ready ? (
          <div className="rounded-[20px] bg-ice p-5" role="status">
            <h2 className="text-2xl leading-tight font-extrabold">{review.added} added · {review.changed} changed · {review.removed} removed</h2>
            <p className="mt-2 font-semibold">{board.enabled
              ? 'Publishing updates student schedules immediately.'
              : 'After publishing, activate Finals Mode to show exams on Home.'}</p>
          </div>
        ) : <>
          {review.problems.filter(p => !p.row).map(p => <ErrorText key={p.message}>{p.message}</ErrorText>)}
          {review.problems.some(p => p.row) && <ErrorText>Fix the marked exam rows and review again.</ErrorText>}
        </>}
        {previous && review.differences.length > 0 && (
          <ExamChanges previous={previous.exams} exams={exams} changes={review.differences} />
        )}
        {review.warnings.map((warning, i) => <Notice key={i} tone="warn">{warning}</Notice>)}
        {!!review.unmatched.length && (
          <details className="rounded-xl bg-paper p-4 text-sm font-semibold">
            <summary className="cursor-pointer font-extrabold">{review.unmatched.length} unmatched course {review.unmatched.length === 1 ? 'code' : 'codes'}</summary>
            <p className="mt-2">These codes appear in All finals. They can only match personal schedules once they exist in this semester’s course list.</p>
            <p className="mt-2 max-h-40 overflow-auto">{review.unmatched.join(' · ')}</p>
          </details>
        )}
      </section>}
      <ErrorText>{error}</ErrorText>
      {stale && <ReviewLatest label="finals" load={() => api.get<FinalsBoard>(path)}
        preview={latest => latest.schedules.length ? latest.schedules.map(s => <p key={s.id}>{s.name} · {s.exams.length} exams · {new Date(s.publishedAt).toLocaleString()}</p>) : 'No finals published.'}
        onUseLatest={reload} />}
      <section aria-labelledby="exams-heading">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <h2 id="exams-heading" className="display text-[26px] tracking-tight">Exams · {exams.length}</h2>
          <Button variant="secondary" size="sm" disabled={busy} onClick={() => edit(exams.length)}>Add exam</Button>
        </div>
        <div className="mt-3 flex flex-wrap items-center justify-between gap-3 pb-4">
          <TextField type="search" label="Search exams" hideLabel className="min-w-0 flex-1 basis-[210px]" placeholder="Search exams or row number" value={query} onChange={e => setQuery(e.target.value)} />
          <Filters<Filter> value={filter} onChange={setFilter} options={[
            ['all', 'All'], ['fix', 'Needs fix · ' + rows.filter(r => r.fix).length],
            ['unmatched', 'Unmatched · ' + rows.filter(r => r.missing.length).length],
          ]} />
        </div>
        <ol className="divide-y-[1.5px] divide-navy/15 border-y-2 border-navy">
          {visible.map(({ i, exam, issues, missing, fix }) => (
            <li key={i} value={i + 1} className="flex flex-wrap items-center gap-x-6 gap-y-3 py-4 wrap-anywhere">
              <div className="min-w-0 flex-1 basis-[230px]">
                <div className="flex flex-wrap items-center gap-2">
                  <span className="label text-[11px] text-muted">Row {i + 1}{exam.page && ' · Page ' + exam.page}</span>
                  {!!fix && <Tag tone="alert">Needs fix</Tag>}
                  {!!missing.length && <Tag>Unmatched</Tag>}
                </div>
                <p className="mt-1 text-lg leading-tight font-extrabold">{exam.title || 'Missing course name'}</p>
                <p className="mt-1 text-sm font-bold text-muted">{exam.codes.join(' / ') || 'Missing code'}</p>
                {issues.map((issue, j) => <ErrorText key={j} className="mt-1">{issue}</ErrorText>)}
              </div>
              <div className="min-w-0 flex-1 basis-[180px] text-sm font-semibold">
                <p className="font-extrabold">{exam.date || 'Missing date'} · {exam.start && exam.end ? fmtRange(exam.start, exam.end) : 'Missing time'}</p>
                <p>{[exam.examiner, exam.room].filter(Boolean).join(' · ')}</p>
              </div>
              <div className="flex flex-wrap gap-1">
                <Button size="sm" variant="secondary" disabled={busy} aria-label={'Edit row ' + (i + 1)} onClick={() => edit(i)}>Edit</Button>
                <Button size="sm" variant="danger" disabled={busy} aria-label={'Remove row ' + (i + 1)} onClick={() => remove(i)}>Remove</Button>
              </div>
            </li>
          ))}
        </ol>
        {!visible.length && <p className="py-5 font-semibold text-muted">{exams.length ? 'No exams match these filters.' : 'Add an exam to continue.'}</p>}
      </section>
      <div className="sticky bottom-0 flex flex-wrap justify-end gap-2 border-t-2 border-navy/15 bg-cream pt-3 pb-[max(1rem,env(safe-area-inset-bottom))]">
        <Button variant="secondary" disabled={busy} onClick={cancel}>Cancel</Button>
        <Button busy={busy} disabled={stale} onClick={() => void submit()}>{busy ? (ready ? 'Publishing…' : 'Reviewing…') : ready ? 'Publish schedule' : 'Review changes'}</Button>
      </div>
      {editing !== null && <ExamEditor exam={exams[editing]} close={() => edit(null)} save={exam => {
        const next = [...exams]
        next[editing] = exam
        update(next)
        edit(null)
      }} />}
      <Confirm open={removing !== null} title="Remove exam?" confirmLabel="Remove exam" danger
        body={removing !== null && 'Remove “' + exams[removing].title + '” from this draft?'}
        onClose={() => remove(null)} onConfirm={() => {
          remove(null)
          update(exams.filter((_, i) => i !== removing))
        }} />
    </>
  )
}
