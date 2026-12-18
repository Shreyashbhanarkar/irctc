import { useMemo, useRef, useState } from 'react'
import { Linking, View } from 'react-native'
import { WebView } from 'react-native-webview'
import { api } from '../api'
import { useAuth } from '../auth'
import { colors, space } from '../theme'
import { Button, Loading, Notice } from '../ui'

/** Hosts Razorpay Standard Checkout in a WebView and verifies the result with the API. */
export default function PayScreen({ route, navigation }) {
  const { payment, pnr } = route.params
  const { user } = useAuth()
  const [error, setError] = useState(null)
  const [verifying, setVerifying] = useState(false)
  const done = useRef(false)

  const html = useMemo(() => {
    const r = payment.razorpay
    const options = {
      key: r.keyId,
      order_id: r.orderId,
      amount: r.amount,
      currency: r.currency,
      name: 'RailBook',
      description: `PNR ${pnr}`,
      prefill: { name: r.name, email: r.email, contact: user?.mobile ?? '' },
      theme: { color: colors.navy },
    }
    return `<!doctype html><html><head><meta name="viewport" content="width=device-width,initial-scale=1">
<script src="https://checkout.razorpay.com/v1/checkout.js"></script></head>
<body style="background:#f4f5f7"><script>
function post(m){window.ReactNativeWebView.postMessage(JSON.stringify(m))}
var o=${JSON.stringify(options)};
o.handler=function(r){post({type:'success',data:r})};
o.modal={ondismiss:function(){post({type:'dismiss'})},escape:false};
try{var rz=new Razorpay(o);rz.on('payment.failed',function(r){post({type:'failed',message:r.error&&r.error.description})});rz.open();}
catch(e){post({type:'error',message:String(e)})}
</script></body></html>`
  }, [payment, pnr, user])

  async function onMessage(event) {
    if (done.current) return
    const msg = JSON.parse(event.nativeEvent.data)
    if (msg.type === 'success') {
      done.current = true
      setVerifying(true)
      try {
        await api(`/api/payments/${payment.id}/razorpay/verify`, {
          method: 'POST',
          auth: true,
          body: { razorpayOrderId: msg.data.razorpay_order_id, razorpayPaymentId: msg.data.razorpay_payment_id, razorpaySignature: msg.data.razorpay_signature },
        })
        navigation.navigate('Booking', { pnr, paid: true })
      } catch (e) {
        setError(e.message)
        setVerifying(false)
      }
    } else if (msg.type === 'dismiss') {
      navigation.goBack()
    } else if (msg.type === 'failed') {
      setError(msg.message || 'The payment failed. You can try again.')
    } else if (msg.type === 'error') {
      setError('Couldn’t open the payment window. Check your connection.')
    }
  }

  if (verifying) return <Loading label="Confirming payment…" />

  return (
    <View style={{ flex: 1, backgroundColor: colors.bg }}>
      {error ? (
        <View style={{ padding: space(4) }}>
          <Notice>{error}</Notice>
          <Button title="Back to booking" variant="secondary" onPress={() => navigation.goBack()} />
        </View>
      ) : null}
      <WebView
        style={{ flex: 1 }}
        originWhitelist={['*']}
        source={{ html, baseUrl: 'https://checkout.razorpay.com' }}
        onMessage={onMessage}
        javaScriptEnabled
        domStorageEnabled
        setSupportMultipleWindows={false}
        startInLoadingState
        renderLoading={() => <Loading label="Opening secure checkout…" />}
        onShouldStartLoadWithRequest={(req) => {
          if (/^(https?|about|data|blob):/i.test(req.url)) return true
          Linking.openURL(req.url).catch(() => setError('No app found to complete this payment. Try another method.'))
          return false
        }}
      />
    </View>
  )
}
