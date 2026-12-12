import { Route, Routes } from 'react-router'
import { Layout } from './components/Layout.jsx'
import { SearchPage } from './pages/SearchPage.jsx'
import { ResultsPage } from './pages/ResultsPage.jsx'
import { RegisterPage, SignInPage } from './pages/AuthPages.jsx'
import { AccountPage } from './pages/AccountPage.jsx'
import { NotFoundPage } from './pages/NotFoundPage.jsx'

export function App() {
  return (
    <Routes>
      <Route element={<Layout />}>
        <Route index element={<SearchPage />} />
        <Route path="trains" element={<ResultsPage />} />
        <Route path="sign-in" element={<SignInPage />} />
        <Route path="register" element={<RegisterPage />} />
        <Route path="account" element={<AccountPage />} />
        <Route path="*" element={<NotFoundPage />} />
      </Route>
    </Routes>
  )
}
