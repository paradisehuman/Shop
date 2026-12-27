import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { useState } from 'react'
import { BrowserRouter, Link, NavLink, Route, Routes } from 'react-router'
import { BasketPage } from './pages/BasketPage'
import { CheckoutPage } from './pages/CheckoutPage'
import { OrdersPage } from './pages/OrdersPage'
import { ProductsPage } from './pages/ProductsPage'
import { useBasket } from './shop'

export function App() {
  // Errors are shown with a "Try again" button, so there are no silent retries.
  const [client] = useState(() => new QueryClient({ defaultOptions: { queries: { retry: false } } }))

  return (
    <QueryClientProvider client={client}>
      <BrowserRouter>
        <Header />
        <main>
          <Routes>
            <Route path="/" element={<ProductsPage />} />
            <Route path="/basket" element={<BasketPage />} />
            <Route path="/checkout" element={<CheckoutPage />} />
            <Route path="/orders" element={<OrdersPage />} />
            <Route path="*" element={<NotFoundPage />} />
          </Routes>
        </main>
      </BrowserRouter>
    </QueryClientProvider>
  )
}

function Header() {
  const { data: basket } = useBasket()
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
      </nav>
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
