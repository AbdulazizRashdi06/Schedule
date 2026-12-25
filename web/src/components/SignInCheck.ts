import 'altcha'
import type { Challenge } from 'altcha/types'

// The native dialog traps focus and sits above the existing “fresh code” dialog too.
export function checkSignIn(challenge: Challenge): Promise<string> {
  return new Promise((resolve, reject) => {
    if (!window.isSecureContext || !window.HTMLDialogElement?.prototype.showModal) {
      return reject(new Error('Open Classy in an up-to-date browser over HTTPS to complete the security check.'))
    }
    if (document.getElementById('sign-in-check')) return reject(new Error('Finish the open security check first.'))
    const dialog = document.createElement('dialog')
    dialog.id = 'sign-in-check'
    dialog.className = 'm-auto w-[calc(100%-2rem)] max-w-[400px] rounded-[28px] bg-cream p-6 text-navy shadow-xl backdrop:bg-black/45'
    dialog.setAttribute('aria-labelledby', 'sign-in-check-title')
    dialog.setAttribute('aria-describedby', 'sign-in-check-description')
    const title = document.createElement('h2')
    title.id = 'sign-in-check-title'
    title.className = 'display text-[30px] leading-tight tracking-tight'
    title.textContent = 'Security check'
    const description = document.createElement('p')
    description.id = 'sign-in-check-description'
    description.className = 'mt-2 mb-5 text-[15px] font-medium text-muted'
    description.textContent = 'We’ve seen a lot of sign-in attempts. Check the box to continue.'

    const widget = document.createElement('altcha-widget')
    widget.setAttribute('configuration', JSON.stringify({
      challenge, humanInteractionSignature: false, hideFooter: true, hideLogo: true,
    }))
    widget.className = [
      'block [--altcha-max-width:100%] [--altcha-border-radius:16px] [--altcha-checkbox-border-color:var(--color-muted)]',
      '[--altcha-color-base:var(--color-paper)] [--altcha-color-base-content:var(--color-navy)] [--altcha-color-primary:var(--color-navy)]',
    ].join(' ')
    const cancel = document.createElement('button')
    cancel.type = 'button'
    cancel.textContent = 'Cancel'
    cancel.className = 'press mt-5 h-12 w-full rounded-full border-2 border-navy font-bold'

    function finish(proof?: string, message = 'Security check cancelled.') {
      if (!dialog.isConnected) return
      window.clearTimeout(timeout)
      window.removeEventListener('pagehide', dismiss)
      window.removeEventListener('popstate', dismiss)
      dialog.close()
      dialog.remove()
      if (proof) resolve(proof)
      else reject(new Error(message))
    }
    const dismiss = () => finish()
    const timedOut = () => finish(undefined, 'The security check timed out. Please try again.')
    const timeout = window.setTimeout(timedOut, 120_000)
    cancel.onclick = dismiss
    dialog.oncancel = dismiss
    dialog.onkeydown = (event) => {
      if (event.key === 'Escape') event.stopPropagation()
    }
    window.addEventListener('pagehide', dismiss)
    window.addEventListener('popstate', dismiss)
    widget.addEventListener('load', () => widget.querySelector<HTMLInputElement>('input[type="checkbox"]')?.focus(), { once: true })
    widget.addEventListener('expired', timedOut)
    widget.addEventListener('verified', (event) => {
      finish((event as CustomEvent<{ payload: string }>).detail.payload, 'Security check failed. Please try again.')
    })
    dialog.append(title, description, widget, cancel)
    document.body.append(dialog)
    dialog.showModal()
  })
}
