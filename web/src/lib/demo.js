/** Shared demo logins (seeded by Identity when Demo:Enabled is on). See docs/USER_GUIDE.md. */
export const DEMO_PASSWORD = 'Demo@2026'

export const DEMO_ACCOUNTS = [
  { email: 'admin@railbook.demo', name: 'Neha Kapoor', role: 'Admin', note: 'Admin panel: overview, bookings, payments, users, trains.' },
  { email: 'traveller@railbook.demo', name: 'Asha Verma', role: 'Traveller', note: 'Book, pay, cancel and track tickets.' },
  { email: 'family@railbook.demo', name: 'Rahul Mehta', role: 'Traveller', note: 'Second customer, e.g. for group or Tatkal bookings.' },
  { email: 'tester@railbook.demo', name: 'QA Tester', role: 'Traveller', note: 'Free to break: cancellations, failed payments, edge cases.' },
]
