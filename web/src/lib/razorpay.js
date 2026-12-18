/**
 * Razorpay Checkout (https://razorpay.com/docs/payments/payment-gateway/web-integration/standard/).
 * The order is created server-side; the browser only opens Checkout for it and
 * hands the signed result back to RailBook, which verifies it before trusting it.
 */

const SCRIPT_URL = 'https://checkout.razorpay.com/v1/checkout.js'

let loading = null

export function loadRazorpay() {
  if (window.Razorpay) return Promise.resolve(window.Razorpay)
  if (!loading) {
    loading = new Promise((resolve, reject) => {
      const script = document.createElement('script')
      script.src = SCRIPT_URL
      script.async = true
      script.onload = () => resolve(window.Razorpay)
      script.onerror = () => {
        loading = null
        reject(new Error("Couldn't reach Razorpay. Check your connection and try again."))
      }
      document.body.appendChild(script)
    })
  }
  return loading
}

export class CheckoutDismissed extends Error {
  constructor() {
    super('Payment window closed before paying.')
    this.name = 'CheckoutDismissed'
  }
}

/**
 * Opens Checkout for a payment returned by POST /api/payments.
 * Resolves with { razorpayOrderId, razorpayPaymentId, razorpaySignature };
 * rejects with CheckoutDismissed if the customer closes it.
 */
export async function openCheckout(payment, { description, mobile } = {}) {
  const Razorpay = await loadRazorpay()
  const rp = payment.razorpay
  return new Promise((resolve, reject) => {
    const checkout = new Razorpay({
      key: rp.keyId,
      order_id: rp.orderId,
      amount: rp.amount,
      currency: rp.currency,
      name: 'RailBook',
      description: description ?? `PNR ${payment.pnr}`,
      prefill: { name: rp.name, email: rp.email, contact: mobile },
      notes: { pnr: payment.pnr },
      theme: { color: '#1b3a6b' },
      retry: { enabled: true, max_count: 3 },
      handler: (result) =>
        resolve({
          razorpayOrderId: result.razorpay_order_id,
          razorpayPaymentId: result.razorpay_payment_id,
          razorpaySignature: result.razorpay_signature,
        }),
      modal: { ondismiss: () => reject(new CheckoutDismissed()), confirm_close: true },
    })
    checkout.open()
  })
}
