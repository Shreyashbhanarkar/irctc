import { describe, expect, it, vi } from 'vitest'
import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes, useLocation } from 'react-router'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { SearchForm } from './SearchForm.jsx'

const STATIONS = {
  new: [{ code: 'NDLS', name: 'New Delhi', city: 'New Delhi' }],
  mum: [
    { code: 'MMCT', name: 'Mumbai Central', city: 'Mumbai' },
    { code: 'CSMT', name: 'Chhatrapati Shivaji Maharaj Terminus', city: 'Mumbai' },
  ],
}

function Results() {
  const location = useLocation()
  return <p data-testid="location">{location.search}</p>
}

function renderForm() {
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (url) => {
    const q = new URL(url, 'http://test').searchParams.get('q').toLowerCase()
    return new Response(JSON.stringify(STATIONS[q.slice(0, 3)] ?? []), { headers: { 'content-type': 'application/json' } })
  })
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  return render(
    <QueryClientProvider client={client}>
      <MemoryRouter>
        <Routes>
          <Route index element={<SearchForm />} />
          <Route path="trains" element={<Results />} />
        </Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  )
}

describe('SearchForm', () => {
  it('requires both stations before searching', async () => {
    const user = userEvent.setup()
    renderForm()

    await user.click(screen.getByRole('button', { name: 'Search trains' }))

    expect(screen.getByText('Choose a departure station.')).toBeInTheDocument()
    expect(screen.getByText('Choose a destination station.')).toBeInTheDocument()
  })

  it('picks stations with the keyboard and navigates to results', async () => {
    const user = userEvent.setup()
    renderForm()

    await user.type(screen.getByRole('combobox', { name: 'From' }), 'new')
    await screen.findByRole('option', { name: /New Delhi/ })
    await user.keyboard('{Enter}')

    await user.type(screen.getByRole('combobox', { name: 'To' }), 'mum')
    await screen.findByRole('option', { name: /Mumbai Central/ })
    await user.keyboard('{ArrowDown}{ArrowUp}{Enter}')

    await user.click(screen.getByRole('button', { name: 'Search trains' }))

    await waitFor(() => expect(screen.getByTestId('location').textContent).toMatch(/from=NDLS&to=MMCT&date=\d{4}-\d{2}-\d{2}/))
  })

  it('swaps departure and destination', async () => {
    const user = userEvent.setup()
    renderForm()

    await user.type(screen.getByRole('combobox', { name: 'From' }), 'new')
    await screen.findByRole('option', { name: /New Delhi/ })
    await user.keyboard('{Enter}')
    await user.click(screen.getByRole('button', { name: 'Swap departure and destination' }))

    expect(screen.getByRole('combobox', { name: 'From' })).toHaveValue('')
    expect(screen.getByRole('combobox', { name: 'To' })).toHaveValue('New Delhi')
  })
})
