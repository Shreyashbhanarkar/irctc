# RailBook Android app: user manual

This manual explains how to install and use the RailBook Android app, built with React Native and Expo. The website is covered in [MANUAL_WEB.md](MANUAL_WEB.md). The app talks to the same backend, so accounts, bookings and PNRs are shared between the two.

- [1. Installing](#1-installing)
- [2. Connecting to the server](#2-connecting-to-the-server)
- [3. The four tabs](#3-the-four-tabs)
- [4. Signing in](#4-signing-in)
- [5. Searching for trains](#5-searching-for-trains)
- [6. Availability and quotas](#6-availability-and-quotas)
- [7. Booking](#7-booking)
- [8. Paying](#8-paying)
- [9. Your ticket and cancelling](#9-your-ticket-and-cancelling)
- [10. PNR status](#10-pnr-status)
- [11. Tatkal waiting room](#11-tatkal-waiting-room)
- [12. Problems and fixes](#12-problems-and-fixes)
- [13. For developers](#13-for-developers)

## 1. Installing

1. On GitHub, open **Releases** and pick the latest `mobile-v1.0.N`. Download **`RailBook.apk`**. The repository is private, so sign in to GitHub on the phone first, or download the file on a PC and copy it to the phone.
2. Open the downloaded file. When Android asks, allow **Install unknown apps** for your browser or file manager.
3. Tap **Install**, then **Open**. The RailBook icon (a white train on navy) appears on the home screen.

To update, install a newer APK over the old one. You stay signed in and your settings are kept.

## 2. Connecting to the server

The APK comes set to the server address that was current when it was built. The AWS demo gets a **new HTTPS address every time it is started**. If the app shows *can't reach the server*:

1. Get the current link: the **App (HTTPS)** line in the latest *Power (dev on AWS)* run on GitHub.
2. In the app, open **Account → Server**.
3. Paste the link, for example `https://<words>.trycloudflare.com`, and tap **Save server**.

**Reset to default** goes back to the address the APK was built with. You never need to reinstall to change servers.

## 3. The four tabs

| Tab | What it is for |
| --- | --- |
| **Book** | Search trains and start a booking |
| **My bookings** | Every booking on your account, newest first |
| **PNR status** | Look up any PNR, no sign-in needed |
| **Account** | Sign in or out, your details, the server address, help |

## 4. Signing in

You can search and check availability without signing in. Booking needs an account.

- **Demo accounts:** on **Account → Sign in**, tap any account under **Try a demo account** to sign in with one tap. The password for all of them is `Demo@2026`.

  | Account | Role |
  | --- | --- |
  | `traveller@railbook.demo` | Traveller |
  | `family@railbook.demo` | Traveller |
  | `tester@railbook.demo` | Traveller, for edge cases |
  | `admin@railbook.demo` | Admin. The admin panel is on the website only; in the app this account books like any other. |

- **New account:** tap **Create an account** and enter:
  - your full name
  - an email
  - a 10-digit mobile number
  - a password of 8 or more characters with a letter and a number

The app keeps you signed in securely on the device, using Android's encrypted storage. **Sign out** is on the Account tab.

## 5. Searching for trains

1. On **Book**, tap **From** and type a station, city or code (for example `Pune` or `NDLS`), then pick it from the list. Do the same for **To**. **Swap** switches the two.
2. Pick the **Date of journey** from the row of days: **Today**, **Tomorrow**, then the next 60 days. Swipe sideways to see more.
3. Optionally pick a **class**, for example `3A · AC 3 Tier`. **All classes** is the default.
4. Tap **Search trains**.

The results list shows each train's number, name, departure and arrival, duration and the fare for every class. Pull down to refresh. If nothing runs that day you'll see **No trains on this date**; try another date.

## 6. Availability and quotas

Tap a class on a train to open its live availability. Under **Choose a quota** you'll see:

| Quota | Who it is for |
| --- | --- |
| General | Everyone |
| Tatkal | Last-minute bookings at a higher fare. Opens the day before the journey. |
| Ladies | Women travellers |
| Senior citizen | Senior citizens |

Each quota shows its fare and status:

- **Available N**: N confirmed berths left
- **RAC N**: a shared berth, which may be upgraded later
- **WL N**: waiting list
- **Regret**: full

The button on each quota reads:

| Button | Meaning |
| --- | --- |
| **Book now** | You can book this quota |
| **Sign in to book** | You need to sign in first |
| **Not open yet** | Tatkal hasn't opened |
| **Not available** | The quota is full |

## 7. Booking

On **Passenger details**:

1. Fill in each passenger: **Full name**, **Age** (5 or older), gender and berth preference. **No preference** is fine.
2. Tap **+ Add passenger** for more, up to 6 (4 on Tatkal).
3. Optionally switch on **Book only if confirmed berths are available**. The app then refuses the booking rather than putting anyone on RAC or the waiting list.
4. Check the fare. Tatkal bookings show a separate **Tatkal charge**.
5. Tap **Continue to payment**.

Your berths are now **held for 10 minutes** and you have a PNR. The booking screen counts down the time left.

## 8. Paying

Tap **Pay ₹…**. Razorpay's secure checkout opens inside the app with UPI, cards and net banking. The demo is in **test mode**, so no real money moves:

| Method | Test details |
| --- | --- |
| Card | `5267 3181 8797 5449`, any future expiry, CVV `123`, OTP `1234` |
| UPI | `success@razorpay` succeeds; `failure@razorpay` fails |

After paying, you'll see **Confirming your payment…** for a second or two, then your confirmed ticket.

- If you close checkout or the payment fails, nothing is charged. Tap **Pay** again before the countdown ends.
- **Cancel booking** on an unpaid booking releases the held seats. Nothing is charged.
- When the countdown ends, the booking shows **Hold expired**. Book again.

## 9. Your ticket and cancelling

Open any booking from **My bookings**. A confirmed ticket shows:

- the PNR, train, date, route, class and quota
- **for each passenger:** booked status, current status, coach, seat and berth
- the fare, plus any refunds

Pull down to refresh. RAC and waitlisted passengers move up automatically when others cancel.

**To cancel:**

1. Under **Cancel tickets**, select the passengers to cancel. You can pick some or all of them.
2. Tap **Cancel selected**. The app shows the refund and the cancellation charge before you confirm.
3. Confirm. The refund goes back to the original payment method automatically, and the ticket shows **Refunded**.

## 10. PNR status

Open the **PNR status** tab, enter the 10-digit **PNR number** and tap **Check status**. This works for any PNR, including ones booked on the website or by someone else. Passenger names and the fare are hidden for privacy.

## 11. Tatkal waiting room

Tatkal opens the day before the journey, at **10:00** for AC classes and **11:00** for non-AC classes (India time). During the opening rush, tapping **Book now** takes you to the **Waiting room**:

- You see your position and the estimated wait. The screen updates by itself every few seconds; keep the app open.
- When your turn comes you are **Admitted**, and the app takes you back to finish the booking. The admission lasts only a few minutes.
- **Leave the queue** gives up your place.

## 12. Problems and fixes

| What you see | What to do |
| --- | --- |
| Can't reach the server / network error | Set the current link under **Account → Server** ([section 2](#2-connecting-to-the-server)). If that fails too, the AWS demo is stopped; ask the owner to run *Power → start*. |
| Stuck on **Starting RailBook…** | Check the phone's internet connection, then reopen the app. |
| "Email or password is incorrect" | Demo accounts use `Demo@2026`. |
| "Account locked" | Wait 15 minutes, or ask an admin to unlock it on the website. |
| Android blocks the install | Allow **Install unknown apps** for the app you opened the APK from. "Play Protect" may warn because the APK isn't from the Play Store; choose **Install anyway**. |
| Hold expired | The 10-minute payment window ended. Book again. |
| Payment done but still awaiting payment | Wait a few seconds and pull down to refresh. |

## 13. For developers

| Item | Detail |
| --- | --- |
| Source | [`mobile/`](../mobile) (Expo SDK, React Native, plain JavaScript) |
| API | The same REST API as the website; see [API.md](API.md) |
| Check the bundle locally | `./scripts/mobile.sh npx expo export --platform android` (runs in Docker; no Node or Android SDK on the host) |
| Default server | `mobile/app.json` → `expo.extra.apiUrl` |
| Build the APK | GitHub → Actions → **Mobile APK** → Run workflow. Set `api_url` to the server link. The APK is attached to a `mobile-v1.0.N` release and to the run's artifacts. |
| Package id | `com.railbook.app` |
