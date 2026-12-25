import { useEffect, useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import { Button, Confirm, ErrorText, Loading, Notice, Tag } from '../components/ui'
import { api, errorText } from '../lib/api'
import { examTextKey } from '../lib/finals'
import type { FinalExam, FinalSchedule, Semester } from '../lib/types'
import { clearTimetableCache } from '../student/timetable'
import { PageTitle, useAdmin } from './AdminLayout'
import { LoadError, staleEdit, useAdminQuery } from './AdminQuery'
import FinalsReview from './FinalsReview'

export interface FinalsBoard {
  enabled: boolean
  isCurrent: boolean
  revision: string
  courseCodes: string[]
  schedules: FinalSchedule[]
  winter2026: boolean
}
export interface FinalsDraft {
  id: number | null
  name: string
  exams: FinalExam[]
  warnings: string[]
  source?: string
}
const winterName = 'Bachelor · Winter 2026'
const pathFor = (semester: Semester) => '/admin/semesters/' + semester.id + '/finals'

export default function FinalsAdmin() {
  const { semester } = useAdmin()
  const { data, error, retry } = useAdminQuery<FinalsBoard>(semester && pathFor(semester))
  if (!semester) return <>
    <PageTitle title="Finals." />
    <p className="font-semibold">Create a semester in <Link className="underline" to="/admin/upload">Upload</Link> before adding exams.</p>
  </>
  if (error) return <LoadError error={error} retry={retry} label="finals" />
  if (!data) return <Loading label="Loading finals" />
  return <ManageFinals key={semester.id} semester={semester} initial={data} reload={retry} />
}

function ManageFinals({ semester, initial, reload }: { semester: Semester; initial: FinalsBoard; reload: () => void }) {
  const path = pathFor(semester)
  const [board, setBoard] = useState(initial)
  const [draft, setDraft] = useState<FinalsDraft | null>(null)
  const [notice, setNotice] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const [confirm, setConfirm] = useState<'mode' | FinalSchedule | null>(null)
  const input = useRef<HTMLInputElement>(null)
  const replacing = useRef<FinalSchedule | null>(null)
  const total = board.schedules.reduce((n, s) => n + s.exams.length, 0)
  const known = new Set(board.courseCodes.map(examTextKey))
  const published = new Set(board.schedules.flatMap(s => s.exams.flatMap(e => e.codes.map(examTextKey))))
  const matched = [...published].filter(code => known.has(code)).length
  const source = draft?.source
  useEffect(() => () => { if (source?.startsWith('blob:')) URL.revokeObjectURL(source) }, [source])
  const active = useRef(true)
  useEffect(() => {
    active.current = true
    return () => { active.current = false }
  }, [])

  function start(next: FinalsDraft | null) {
    setDraft(next)
    setError('')
    setNotice('')
    window.scrollTo({ top: 0, behavior: 'instant' })
  }
  function saved(updated: FinalsBoard, message: string) {
    clearTimetableCache()
    if (!active.current) return
    setBoard(updated)
    start(null)
    setNotice(message)
  }
  function choose(current: FinalSchedule | null) {
    replacing.current = current
    input.current?.click()
  }
  async function extract(file?: File) {
    if (busy) return
    setError('')
    setNotice('')
    if (file && (!/\.pdf$/i.test(file.name) || file.size > 5 * 1024 * 1024 || !file.size)) {
      setError('Choose a PDF up to 5 MB.')
      return
    }
    const target = file ? replacing.current : null
    setBusy(true)
    try {
      const form = new FormData()
      if (file) form.append('file', file)
      type Extracted = Pick<FinalsDraft, 'exams' | 'warnings'>
      const result = file ? await api.form<Extracted>(path + '/pdf', form) : await api.get<Extracted>(path + '/winter-2026')
      if (!active.current) return
      start({
        id: target?.id ?? null,
        name: target?.name ?? (file ? file.name.replace(/\.pdf$/i, '').slice(0, 100) : winterName),
        source: file ? URL.createObjectURL(file) : '/api' + path + '/winter-2026.pdf',
        ...result,
      })
    } catch (e) {
      setError(errorText(e))
    } finally { setBusy(false) }
  }
  if (draft) return <FinalsReview path={path} board={board} initial={draft} semester={semester.name}
    cancel={() => start(null)} saved={saved} reload={reload} />

  const toggle = board.enabled ? 'Turn off Finals Mode' : 'Activate Finals Mode'
  return (
    <>
      <PageTitle title="Finals." kicker={semester.name} sub="Publish exam schedules and choose what students see on Home." />
      {notice && <div role="status"><Notice>{notice}</Notice></div>}
      <div className="flex flex-wrap items-center justify-between gap-5 rounded-[24px] bg-navy p-6 text-cream">
        <div className="min-w-0 flex-1 basis-[250px]">
          <div className="flex flex-wrap items-center gap-3">
            <h2 className="display text-[28px] leading-tight tracking-tight">Finals Mode</h2>
            <Tag tone={board.enabled ? 'sky' : 'ice'}>{board.enabled ? 'On' : 'Off'}</Tag>
          </div>
          <p className="mt-2 text-[15px] font-semibold text-ice">{!board.isCurrent
            ? 'Prepare schedules here. Activation is available only for the current semester.'
            : board.enabled ? 'Students see their own exams on Home and all published finals in the menu.'
              : total ? 'Students still see classes. Activate to show their exams.' : 'Publish a schedule below before switching Home to exams.'}</p>
        </div>
        <Button variant="cream" className="disabled:bg-cream/15! disabled:text-cream/85!" disabled={busy || (!board.enabled && (!total || !board.isCurrent))}
          onClick={() => setConfirm('mode')}>{toggle}</Button>
      </div>
      {total > 0 && <Notice tone={matched ? 'info' : 'warn'}>
        {matched} of {published.size} published course codes match {semester.name}.
        {matched < published.size && ' Unmatched codes appear only in All finals.'}
      </Notice>}
      <section aria-labelledby="finals-heading">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <h2 id="finals-heading" className="display text-[26px] tracking-tight">Published schedules</h2>
          <Button disabled={busy} onClick={() => choose(null)}>Upload PDF</Button>
          <input ref={input} hidden type="file" aria-label="Finals PDF" accept="application/pdf,.pdf" onChange={e => {
            const file = e.target.files?.[0]
            e.target.value = ''
            if (file) void extract(file)
          }} />
        </div>
        <p className="mt-2 text-[14px] font-semibold text-muted">Add one PDF per schedule. Use a table with selectable text, up to 5 MB.</p>
        {busy && <p className="mt-4 font-bold" role="status">Reading exams…</p>}
        <ErrorText className="mt-4">{error}</ErrorText>
        <div className="mt-4 divide-y-[1.5px] divide-navy/15 border-y-2 border-navy">
          {!total && <p className="py-6 font-semibold text-muted">No finals published for {semester.name}.</p>}
          {board.schedules.map(s => (
            <article className="flex flex-wrap items-center justify-between gap-3 py-5" key={s.id}>
              <div className="min-w-0 flex-1 basis-[200px]">
                <h3 className="text-xl leading-tight font-extrabold wrap-anywhere">{s.name}</h3>
                <p className="mt-1 text-sm font-semibold text-muted">{s.exams.length} {s.exams.length === 1 ? 'exam' : 'exams'} · Updated {new Date(s.publishedAt).toLocaleDateString('en-GB', { timeZone: 'Asia/Muscat', dateStyle: 'medium' })}</p>
              </div>
              <div className="flex flex-wrap gap-2">
                <Button size="sm" variant="secondary" disabled={busy} onClick={() => start({ id: s.id, name: s.name, exams: s.exams, warnings: [] })}>Review &amp; edit</Button>
                <Button size="sm" variant="secondary" disabled={busy} onClick={() => choose(s)}>Replace PDF</Button>
                <Button size="sm" variant="danger" disabled={busy} onClick={() => setConfirm(s)}>Withdraw</Button>
              </div>
            </article>
          ))}
        </div>
      </section>
      {board.winter2026 && !board.schedules.some(s => s.name === winterName) && (
        <section className="flex flex-wrap items-center justify-between gap-4 rounded-[22px] bg-ice p-5">
          <div className="min-w-0 flex-1 basis-[220px]">
            <p className="label text-[11px]">Ready to review</p>
            <h2 className="mt-1 text-xl font-extrabold">{winterName}</h2>
            <p className="mt-1 text-sm font-semibold">95 exams · 31 Dec 2026 – 12 Jan 2027. The noon exams end at 2 PM.</p>
          </div>
          <Button disabled={busy} onClick={() => void extract()}>Review Winter 2026</Button>
        </section>
      )}
      <Confirm open={!!confirm} title={confirm === 'mode' ? toggle + '?' : 'Withdraw this schedule?'}
        confirmLabel={confirm === 'mode' ? toggle : 'Withdraw schedule'} danger={confirm !== 'mode'}
        body={confirm === 'mode'
          ? (board.enabled ? 'Home will show classes again. Published finals and course choices are kept.'
            : (matched ? 'Home will show each student’s matching exams.' : 'No published codes match this semester. Students will have no personal exams on Home.')
              + ' The student menu will list all published exams (' + total + ').')
          : confirm && ('This removes “' + confirm.name + '” from published finals. ' +
            (board.enabled && board.schedules.length === 1 ? 'Home will switch back to classes.' : 'Other schedules stay unchanged.'))}
        onClose={() => setConfirm(null)}
        onConfirm={async () => {
          if (!confirm) return
          try {
            if (confirm === 'mode') {
              const next = await api.put<FinalsBoard>(path + '/mode', { revision: board.revision, enabled: !board.enabled })
              saved(next, next.enabled ? 'Finals Mode is on.' : 'Finals Mode is off. Students see classes again.')
            } else {
              const next = await api.post<FinalsBoard>(path + '/' + confirm.id + '/withdraw', { revision: board.revision })
              saved(next, 'Schedule withdrawn.')
            }
          } catch (e) {
            if (staleEdit(e)) { setConfirm(null); setError(errorText(e)); return }
            throw e
          }
        }} />
      {error && <Button variant="secondary" className="self-start" onClick={reload}>Refresh schedules</Button>}
    </>
  )
}
