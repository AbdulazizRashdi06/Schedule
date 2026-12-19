/** In Snap mode the timetable rests on one page until a decisive sideways swipe
 * ends. The browser still owns vertical scrolling, taps and pinch-to-zoom. */
export function snapPaging(el: HTMLElement, pageWidth: (strip: HTMLElement) => number) {
  const controller = new AbortController()
  const { signal } = controller
  let pointer: { id: number; x: number; y: number } | undefined
  let dragged = false

  function step(direction: number) {
    const width = pageWidth(el)
    if (!width) return
    const index = Math.round(el.scrollLeft / width) + Math.sign(direction)
    const target = Math.max(0, Math.min(el.childElementCount - 1, index))
    el.scrollTo({ left: target * width, behavior: 'instant' })
  }

  el.addEventListener('pointerdown', e => {
    pointer = e.isPrimary && e.button === 0 ? { id: e.pointerId, x: e.clientX, y: e.clientY } : undefined
    dragged = false
  }, { signal })
  el.addEventListener('dragstart', e => {
    // Dragging a class link should still switch days on desktop.
    if (pointer) e.preventDefault()
  }, { signal })
  el.addEventListener('pointermove', e => {
    if (pointer?.id !== e.pointerId || dragged) return
    const x = Math.abs(e.clientX - pointer.x)
    const y = Math.abs(e.clientY - pointer.y)
    if (Math.max(x, y) < 7) return
    if (y >= x) { pointer = undefined; return }
    dragged = true
    el.setPointerCapture(e.pointerId)
  }, { signal })
  el.addEventListener('pointerup', e => {
    if (pointer?.id !== e.pointerId) return
    const dx = pointer.x - e.clientX
    const dy = pointer.y - e.clientY
    pointer = undefined
    if (Math.abs(dx) >= 32 && Math.abs(dx) > Math.abs(dy)) {
      dragged = true
      step(dx)
    }
  }, { signal })
  el.addEventListener('pointercancel', () => { pointer = undefined }, { signal })
  el.addEventListener('click', e => {
    if (!dragged || e.detail === 0) return
    dragged = false
    e.preventDefault()
    e.stopPropagation()
  }, { signal, capture: true })

  // A trackpad swipe sends many wheel events, including an inertial tail.
  let last = -Infinity
  let moved = 0
  let committed = false
  el.addEventListener('wheel', e => {
    if (e.ctrlKey) return
    const delta = e.shiftKey && !e.deltaX ? e.deltaY : e.deltaX
    if (!delta || (!e.shiftKey && Math.abs(delta) <= Math.abs(e.deltaY))) return
    e.preventDefault()
    if (e.timeStamp - last > 160) { moved = 0; committed = false }
    last = e.timeStamp
    moved += delta * (e.deltaMode === 0 ? 1 : e.deltaMode === 1 ? 16 : el.clientWidth)
    if (!committed && Math.abs(moved) >= 32) { committed = true; step(moved) }
  }, { signal, passive: false })

  return () => controller.abort()
}
