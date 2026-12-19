/** Hand-lettered so the small mode indicator doesn't need a third web font. */
export default function SnapLabel({ small = false }: { small?: boolean }) {
  return (
    <span className={small ? 'pointer-events-none absolute top-full right-0 mt-1.5 w-[68px] -rotate-3' : 'w-[94px] max-w-full -rotate-3'}>
      {!small && <span className="sr">Snap mode</span>}
      <svg aria-hidden="true" viewBox="0 0 109 27" className="w-full" fill="none" stroke="currentColor"
        strokeWidth={small ? 2.2 : 2} strokeLinecap="round" strokeLinejoin="round">
        <g transform="translate(5 0) skewX(-10)">
          <path d="M9 9C7 7 2 9 3 11c.5 1.6 6 1.5 6 4 0 3-6 4.1-7 2M13 9l-.4 9c2-7 5-10 7-9 2 1-.5 9 3 8" />
          <path d="M33 11c-1-5-10-1-8 6 1 3 6-1 8-7-.5 3-1 9 2 7M39 9l-1 16m1-12c5-8 11-4 8 1-1 3-5 5-8 3" />
          <path transform="translate(6 0)" d="M54 9l-.1 9c2-7 6-14 6-2 4-10 6-10 6-3 0 4 0 5 2 4M75 9c-4-1-8 8-3 9 4 1 7-8 3-9" />
          <path transform="translate(6 0)" d="M86 11c-2-5-8 0-7 5 1 5 8-1 8-13 0 0-2 14 2 14M91 14c6-1 6-7 2-5-5 2-4 13 4 7" />
        </g>
      </svg>
    </span>
  )
}
