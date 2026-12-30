import { QueryClientProvider } from '@tanstack/react-query'
import { useState } from 'react'
import { BrowserRouter, Link, Navigate, NavLink, Outlet, Route, Routes, useLocation } from 'react-router'
import { ConfirmEmailNote } from './ConfirmEmailNote'
import { BasketPage } from './pages/BasketPage'
import { CheckoutPage } from './pages/CheckoutPage'
import { ConfirmEmailPage } from './pages/ConfirmEmailPage'
import { ForgotPasswordPage } from './pages/ForgotPasswordPage'
import { ManagePage } from './pages/ManagePage'
import { OrdersPage } from './pages/OrdersPage'
import { OrdersToShipPage } from './pages/OrdersToShipPage'
import { PaymentPage } from './pages/PaymentPage'
import { ProductsPage } from './pages/ProductsPage'
import { ResetPasswordPage } from './pages/ResetPasswordPage'
import { ReturnsPage } from './pages/ReturnsPage'
import { SignInPage } from './pages/SignInPage'
import { createClient, useBasket, useMe, useSignOut } from './shop'
import { ChangeError, LoadError, Loading } from './ui'

export function App() {
  const [client] = useState(createClient)

  return (
    <QueryClientProvider client={client}>
      <BrowserRouter>
        <Header />
        <main>
          <Reminder />
          <Routes>
            <Route path="/" element={<ProductsPage />} />
            {/* The keys give each form its own fields and error. */}
            <Route path="/sign-in" element={<SignInPage key="sign-in" />} />
            <Route path="/register" element={<SignInPage key="register" isNew />} />
            <Route path="/forgot-password" element={<ForgotPasswordPage />} />
            <Route path="/reset-password" element={<ResetPasswordPage />} />
            <Route path="/confirm-email" element={<ConfirmEmailPage />} />
            <Route element={<SignedInOnly />}>
              <Route path="/basket" element={<BasketPage />} />
              <Route path="/checkout" element={<CheckoutPage />} />
              <Route path="/payment/:id" element={<PaymentPage />} />
              <Route path="/orders" element={<OrdersPage />} />
              <Route element={<AdminOnly />}>
                <Route path="/manage" element={<ManagePage />} />
                <Route path="/manage/orders" element={<OrdersToShipPage />} />
                <Route path="/manage/returns" element={<ReturnsPage />} />
              </Route>
            </Route>
            <Route path="*" element={<NotFoundPage />} />
          </Routes>
        </main>
      </BrowserRouter>
    </QueryClientProvider>
  )
}

/** On every page, except the one that confirms the email. That page shows it only if its link does not work. */
function Reminder() {
  const { pathname } = useLocation()
  return pathname === '/confirm-email' ? null : <ConfirmEmailNote />
}

function SignedInOnly() {
  const { data: me, error, refetch } = useMe()
  const { pathname } = useLocation()

  if (me === undefined) return error ? <LoadError error={error} onRetry={refetch} /> : <Loading />
  return me ? <Outlet /> : <Navigate to="/sign-in" replace state={{ from: pathname }} />
}

/** Goes inside SignedInOnly. The API checks the admin again. This only explains it. */
function AdminOnly() {
  const { data: me } = useMe()
  if (me?.isAdmin) {
    return (
      <>
        <nav aria-label="Manage">
          <NavLink to="/manage" end>
            Manage products
          </NavLink>
          <NavLink to="/manage/orders">Orders to send</NavLink>
          <NavLink to="/manage/returns">Returns</NavLink>
        </nav>
        <Outlet />
      </>
    )
  }
  return (
    <>
      <title>Only for the admin · Shop</title>
      <h1>Only for the admin</h1>
      <p>Only an admin can open this page.</p>
      <Link to="/">See the products</Link>
    </>
  )
}

function Header() {
  const { data: me } = useMe()
  const { data: basket } = useBasket()
  const signOut = useSignOut()
  const count = basket?.items.reduce((sum, item) => sum + item.quantity, 0) ?? 0

  return (
    <header className="site-header">
      <Link to="/" className="brand">
        <img src="/favicon.svg" alt="" />
        Shop
      </Link>
      <nav aria-label="Main">
        <NavLink to="/" end>
          Products
        </NavLink>
        <NavLink to="/basket">
          Basket{count > 0 && <span className="count" aria-label={`, ${count} in it`}>{count}</span>}
        </NavLink>
        <NavLink to="/orders">Orders</NavLink>
        {me?.isAdmin && <NavLink to="/manage">Manage</NavLink>}
        {me === null && <NavLink to="/sign-in">Sign in</NavLink>}
      </nav>
      {me && (
        <div className="account">
          <span className="muted">{me.firstName}</span>
          <button type="button" className="quiet" disabled={signOut.isPending} onClick={() => signOut.mutate()}>
            Sign out
          </button>
        </div>
      )}
      <ChangeError error={signOut.error} />
    </header>
  )
}

function NotFoundPage() {
  return (
    <>
      <title>Page not found · Shop</title>
      <h1>This page does not exist</h1>
      <Link to="/">See the products</Link>
    </>
  )
}
