import { QueryClientProvider } from '@tanstack/react-query'
import { useState } from 'react'
import { BrowserRouter, Link, Navigate, NavLink, Outlet, Route, Routes, useLocation } from 'react-router'
import { BasketPage } from './pages/BasketPage'
import { CheckoutPage } from './pages/CheckoutPage'
import { OrdersPage } from './pages/OrdersPage'
import { ProductsPage } from './pages/ProductsPage'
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
          <Routes>
            <Route path="/" element={<ProductsPage />} />
            {/* The keys give each form its own fields and error. */}
            <Route path="/sign-in" element={<SignInPage key="sign-in" />} />
            <Route path="/register" element={<SignInPage key="register" isNew />} />
            <Route element={<SignedInOnly />}>
              <Route path="/basket" element={<BasketPage />} />
              <Route path="/checkout" element={<CheckoutPage />} />
              <Route path="/orders" element={<OrdersPage />} />
            </Route>
            <Route path="*" element={<NotFoundPage />} />
          </Routes>
        </main>
      </BrowserRouter>
    </QueryClientProvider>
  )
}

function SignedInOnly() {
  const { data: me, error, refetch } = useMe()
  const { pathname } = useLocation()

  if (me === undefined) return error ? <LoadError error={error} onRetry={refetch} /> : <Loading />
  return me ? <Outlet /> : <Navigate to="/sign-in" replace state={{ from: pathname }} />
}

function Header() {
  const { data: me } = useMe()
  const { data: basket } = useBasket()
  const signOut = useSignOut()
  const count = basket?.items.reduce((sum, item) => sum + item.quantity, 0) ?? 0

  return (
    <header className="site-header">
      <Link to="/" className="brand">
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
        {me === null && <NavLink to="/sign-in">Sign in</NavLink>}
      </nav>
      {me && (
        <div className="account">
          <span className="muted">{me.firstName}</span>
          <button type="button" className="secondary" disabled={signOut.isPending} onClick={() => signOut.mutate()}>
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
