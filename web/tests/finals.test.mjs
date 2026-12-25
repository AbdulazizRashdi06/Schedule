import assert from 'node:assert/strict'
import test from 'node:test'
import { createServer } from 'vite'

// Use the same module resolution and import.meta.env as the web build.
const vite = await createServer({
  configFile: false,
  root: new URL('..', import.meta.url).pathname,
  server: { middlewareMode: true, hmr: false, watch: null, ws: false },
  optimizeDeps: { noDiscovery: true },
})
const { dayLabel, examClashes, examDate, examTextKey, finished } = await vite.ssrLoadModule('/src/lib/finals.ts')
const { campusTime, isoDate, weekStart } = await vite.ssrLoadModule('/src/lib/slots.ts')
await vite.close()

test('shared exam codes retain hyphens, digits and leading zeroes', () => {
  assert.equal(examTextKey(' ibsm - fe 349 '), 'IBSM-FE349')
  assert.equal(examTextKey('CS 1 010'), 'CS1010')
  assert.notEqual(examTextKey('CS 1 010-L'), examTextKey('CS1010'))
})

test('the year boundary and 2 PM cutoff use the campus date and time', () => {
  const noon = { date: '2026-12-31', start: '12:00', end: '14:00' }
  assert.equal(dayLabel(noon.date), 'Thursday 31 Dec 2026')
  assert.equal(isoDate(weekStart(examDate('2027-01-02'))), '2026-12-27')
  assert.equal(isoDate(weekStart(examDate('2027-01-03'))), '2027-01-03')
  assert.equal(finished(noon, campusTime(new Date('2026-12-31T09:59:59Z'))), false)
  assert.equal(finished(noon, campusTime(new Date('2026-12-31T10:00:00Z'))), true)
})

test('overlapping and nested exams clash while adjacent sittings and different dates stay clear', () => {
  const sitting = (start, end, date = '2027-01-10') => ({ start, end, date })
  const exams = [
    sitting('09:00', '12:00'), sitting('09:00', '10:00'), sitting('10:30', '11:00'),
    sitting('12:00', '14:00'), sitting('12:00', '14:00', '2027-01-11'),
  ]
  assert.deepEqual(examClashes(exams), new Set(exams.slice(0, 3)))
})
