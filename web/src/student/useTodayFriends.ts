import { useEffect, useState } from 'react'
import { api } from '../lib/api'
import type { CampusStatus } from './CampusMode'

export type JoinedSummary = {
  joined: true; hasFriends: boolean; paused: boolean; serverNow: number
  campus: (CampusStatus & { restricted: boolean }) | null
  count: number; stickers: CampusStatus[]; next: { start: string; end: string } | null
}
export type FriendSummary = JoinedSummary | { joined: false }

/** Today lives in the swipe strip even while hidden. Never cache social data with the offline timetable. */
export function useTodayFriends(active: boolean) {
  const [data, setData] = useState<FriendSummary>()
  useEffect(() => {
    let request = 0
    let refresh: number, expiration: number, stale: number
    function clear() {
      request++
      window.clearTimeout(refresh)
      window.clearTimeout(expiration)
      window.clearTimeout(stale)
    }
    async function load() {
      const id = ++request
      const start = Date.now()
      let delay = 30_000
      try {
        const result = await api.get<FriendSummary>('/me/friends?today=true')
        if (request !== id) return
        window.clearTimeout(expiration)
        window.clearTimeout(stale)
        if (Date.now() - start >= delay) throw new Error('Stale summary')
        if (!result.joined || !result.hasFriends) delay = 120_000
        function update() {
          if (!result.joined) { setData(result); return }
          const now = result.serverNow + (Date.now() - start)
          const campus = result.campus && result.campus.expires > now ? result.campus : null
          const stickers = result.stickers.filter(s => s.expires > now)
          setData({ ...result, campus, stickers })
          const next = Math.min(campus?.expires ?? Infinity, ...stickers.map(s => s.expires))
          if (Number.isFinite(next)) expiration = window.setTimeout(update, next - now)
        }
        update()
        stale = window.setTimeout(() => {
          window.clearTimeout(expiration)
          setData(undefined)
        }, delay + 10_000)
      } catch {
        if (request !== id) return
        window.clearTimeout(expiration)
        setData(undefined)
      }
      refresh = window.setTimeout(load, delay)
    }
    function sync() {
      clear()
      setData(undefined)
      if (active && !document.hidden && navigator.onLine) void load()
    }
    sync()
    if (!active) return
    document.addEventListener('visibilitychange', sync)
    window.addEventListener('offline', sync)
    window.addEventListener('online', sync)
    return () => {
      clear()
      document.removeEventListener('visibilitychange', sync)
      window.removeEventListener('offline', sync)
      window.removeEventListener('online', sync)
    }
  }, [active])
  return active ? data : undefined
}
