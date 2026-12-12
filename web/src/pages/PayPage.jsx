import { useState } from 'react'
import { useNavigate, useParams } from 'react-router'
import { useMutation, useQuery } from '@tanstack/react-query'
import { api } from '../lib/api.js'
import { formatFare } from '../lib/format.js'
import { Alert } from '../components/Alert.jsx'
import { Button } from '../components/Button.jsx'
import { Skeleton } from '../components/Skeleton.jsx'
import styles from './PayPage.module.css'
import { usePageTitle } from '../components/usePageTitle.js'

const METHODS = [
  { code: 'upi', name: 'UPI', hint: 'Any UPI app' },
  { code: 'card', name: 'Card', hint: 'Debit or credit card' },
  { code: 'netbanking', name: 'Net banking', hint: 'All major banks' },
]

/**
 * Hosted checkout of the mock payment provider ("RailPay"). It stands in for
 * the page a real provider would host on its own domain: it knows only the
 * order, and tells RailBook the outcome by webhook, never through the browser.
 */
export function PayPage() {
  const { orderId } = useParams()
  const navigate = useNavigate()
  const [method, setMethod] = useState('upi')
  usePageTitle('RailPay checkout')

  const order = useQuery({
    queryKey: ['mock-order', orderId],
    queryFn: ({ signal }) => api(`/api/mock-gateway/orders/${encodeURIComponent(orderId)}`, { signal }),
  })
  const pay = useMutation({
    mutationFn: (outcome) => api(`/api/mock-gateway/orders/${encodeURIComponent(orderId)}/pay`, { method: 'POST', body: { outcome, method } }),
    onSuccess: (result) => navigate(result.returnUrl, { replace: true }),
  })

  return (
    <div className={styles.screen}>
      <main className={styles.card} aria-labelledby="checkout-title">
        <header className={styles.header}>
          <span className={styles.brand}>RailPay</span>
          <span className={styles.testBadge}>Test mode</span>
        </header>

        {order.isPending && (
          <div className={styles.body} aria-busy="true">
            <Skeleton height={16} width="40%" />
            <Skeleton height={32} width="60%" />
          </div>
        )}

        {order.isError && (
          <div className={styles.body}>
            <Alert tone="error" title="This payment link isn't valid">
              {order.error.message}
            </Alert>
          </div>
        )}

        {order.data && (
          <>
            <section className={styles.summary}>
              <p className={styles.merchant}>
                Paying <strong>{order.data.merchant}</strong>
              </p>
              <h1 id="checkout-title" className={`${styles.amount} num`}>
                {formatFare(order.data.amount)}
              </h1>
              <p className={styles.reference}>
                Reference <span className="num">{order.data.reference}</span>
              </p>
            </section>

            {order.data.status !== 'created' ? (
              <div className={styles.body}>
                <Alert tone="info" title="This order is closed">
                  It has already been paid or abandoned.
                </Alert>
                <Button variant="secondary" block onClick={() => navigate(order.data.returnUrl, { replace: true })}>
                  Return to RailBook
                </Button>
              </div>
            ) : (
              <div className={styles.body}>
                <fieldset className={styles.methods}>
                  <legend className={styles.legend}>Payment method</legend>
                  {METHODS.map((m) => (
                    <label key={m.code} className={`${styles.method} ${method === m.code ? styles.methodActive : ''}`}>
                      <input type="radio" name="method" value={m.code} checked={method === m.code} onChange={() => setMethod(m.code)} />
                      <span className={styles.methodName}>{m.name}</span>
                      <span className={styles.methodHint}>{m.hint}</span>
                    </label>
                  ))}
                </fieldset>

                {pay.isError && <Alert tone="error">{pay.error.message}</Alert>}

                <Button block loading={pay.isPending && pay.variables === 'success'} disabled={pay.isPending} onClick={() => pay.mutate('success')}>
                  Pay {formatFare(order.data.amount)}
                </Button>
                <Button block variant="ghost" loading={pay.isPending && pay.variables === 'failure'} disabled={pay.isPending} onClick={() => pay.mutate('failure')}>
                  Simulate a declined payment
                </Button>
              </div>
            )}
          </>
        )}

        <footer className={styles.footer}>Simulated provider. No real money moves and no card details are collected.</footer>
      </main>
    </div>
  )
}
