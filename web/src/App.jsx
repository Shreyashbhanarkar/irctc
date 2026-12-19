import { Route, Routes } from 'react-router'
import { Layout } from './components/Layout.jsx'
import { SearchPage } from './pages/SearchPage.jsx'
import { ResultsPage } from './pages/ResultsPage.jsx'
import { RegisterPage, SignInPage } from './pages/AuthPages.jsx'
import { AccountPage } from './pages/AccountPage.jsx'
import { NotFoundPage } from './pages/NotFoundPage.jsx'
import { BookPage } from './pages/BookPage.jsx'
import { BookingPage } from './pages/BookingPage.jsx'
import { MyBookingsPage } from './pages/MyBookingsPage.jsx'
import { PnrPage } from './pages/PnrPage.jsx'
import { RequireAuth } from './components/RequireAuth.jsx'
import { PayPage } from './pages/PayPage.jsx'
import { QueuePage } from './pages/QueuePage.jsx'
import { HelpPage } from './pages/HelpPage.jsx'
import { AdminLayout } from './pages/admin/AdminLayout.jsx'
import {
  AdminBookingPage,
  AdminBookingsPage,
  AdminOverviewPage,
  AdminPaymentsPage,
  AdminTrainsPage,
  AdminUsersPage,
} from './pages/admin/AdminPages.jsx'

export function App() {
  return (
    <Routes>
      {/* The mock provider's hosted checkout: deliberately outside the RailBook layout. */}
      <Route path="pay/:orderId" element={<PayPage />} />
      <Route element={<Layout />}>
        <Route index element={<SearchPage />} />
        <Route path="trains" element={<ResultsPage />} />
        <Route path="sign-in" element={<SignInPage />} />
        <Route path="register" element={<RegisterPage />} />
        <Route path="account" element={<AccountPage />} />
        <Route path="book" element={<RequireAuth><BookPage /></RequireAuth>} />
        <Route path="bookings" element={<RequireAuth><MyBookingsPage /></RequireAuth>} />
        <Route path="bookings/:pnr" element={<RequireAuth><BookingPage /></RequireAuth>} />
        <Route path="queue" element={<RequireAuth><QueuePage /></RequireAuth>} />
        <Route path="pnr" element={<PnrPage />} />
        <Route path="help" element={<HelpPage />} />
        <Route path="admin" element={<AdminLayout />}>
          <Route index element={<AdminOverviewPage />} />
          <Route path="bookings" element={<AdminBookingsPage />} />
          <Route path="bookings/:pnr" element={<AdminBookingPage />} />
          <Route path="payments" element={<AdminPaymentsPage />} />
          <Route path="users" element={<AdminUsersPage />} />
          <Route path="trains" element={<AdminTrainsPage />} />
        </Route>
        <Route path="*" element={<NotFoundPage />} />
      </Route>
    </Routes>
  )
}
