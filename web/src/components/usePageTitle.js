import { useEffect } from 'react'

const SITE = 'RailBook'

/** Sets document.title to "<title> · RailBook" (or just the site name). */
export function usePageTitle(title) {
  useEffect(() => {
    document.title = title ? `${title} · ${SITE}` : SITE
  }, [title])
}
