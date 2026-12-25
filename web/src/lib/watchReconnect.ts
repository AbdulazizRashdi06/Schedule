// Some browsers restore navigator.onLine after an offline navigation without
// dispatching "online". Check the browser flag only while disconnected. Never
// probe the server or replay a previous write in order to detect recovery.
export function watchReconnect(onReconnect: () => void) {
  let timer: number | undefined
  let delay = 2_000
  function connected() {
    window.clearTimeout(timer)
    timer = undefined
    delay = 2_000
    onReconnect()
  }
  function disconnected() {
    if (timer !== undefined || document.hidden) return
    timer = window.setTimeout(() => {
      timer = undefined
      if (document.hidden) return
      if (navigator.onLine) connected()
      else {
        delay = Math.min(30_000, delay * 2)
        disconnected()
      }
    }, delay)
  }
  function visible() {
    // Subscribers revalidate on visibility. Restart the local check if the
    // device is still disconnected when the tab becomes active again.
    if (!navigator.onLine) disconnected()
  }
  window.addEventListener('online', connected)
  window.addEventListener('offline', disconnected)
  document.addEventListener('visibilitychange', visible)
  visible()
  return () => {
    window.clearTimeout(timer)
    window.removeEventListener('online', connected)
    window.removeEventListener('offline', disconnected)
    document.removeEventListener('visibilitychange', visible)
  }
}
