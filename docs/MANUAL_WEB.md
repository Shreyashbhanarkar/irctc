# RailBook website: user manual

This manual explains how to use the RailBook website, step by step. The Android app is covered in [MANUAL_MOBILE.md](MANUAL_MOBILE.md). Both use the same accounts and bookings.

- [1. Opening the website](#1-opening-the-website)
- [2. Signing in](#2-signing-in)
- [3. Searching for trains](#3-searching-for-trains)
- [4. Checking availability](#4-checking-availability)
- [5. Booking](#5-booking)
- [6. Paying](#6-paying)
- [7. Your ticket](#7-your-ticket)
- [8. My bookings and cancelling](#8-my-bookings-and-cancelling)
- [9. PNR status](#9-pnr-status)
- [10. Tatkal and the waiting room](#10-tatkal-and-the-waiting-room)
- [11. Admin panel](#11-admin-panel)
- [12. Problems and fixes](#12-problems-and-fixes)

## 1. Opening the website

- **Demo on AWS:** use the HTTPS link from the latest *Power (dev on AWS)* run, for example `https://<words>.trycloudflare.com`. The link changes every time the environment is started.
- **On your own computer:** run `docker compose up` in the project folder and open `http://localhost:3000`.

The top bar has **Book**, **PNR status**, **My bookings**, **Help** and, for admins, **Admin**. The footer repeats the main links.

## 2. Signing in

You can search trains, check availability and look up a PNR without an account. Booking, paying and cancelling need one.

**Demo accounts.** Open **Help** and click **Sign in as …** on any card. Every demo account uses the password `Demo@2026`.

| Account | Role |
| --- | --- |
| `admin@railbook.demo` | Admin. Clicking it opens the admin panel. |
| `traveller@railbook.demo` | Traveller |
| `family@railbook.demo` | Traveller |
| `tester@railbook.demo` | Traveller, for edge cases |

**Your own account.** Click **Register** and enter:

- your full name
- an email
- a 10-digit mobile number starting with 6–9
- a password of 8 or more characters with at least one letter and one number

You stay signed in for up to 14 days on the same browser. Use **Account → Sign out** to sign out. After 5 wrong passwords the account is locked for 15 minutes.

## 3. Searching for trains

1. On the home page, type the **From** station. Station names, cities and codes all work, for example `Pune`, `NDLS` or `Mumbai`. Pick a station from the list.
2. Type the **To** station. The swap button switches From and To.
3. Choose the **date**. Booking opens 120 days ahead.
4. Optionally choose a **class**.
5. Click **Search trains**. The popular routes under the search box search tomorrow's trains in one click.

**Search results** show every train with its departure and arrival time, duration, distance and the fare for each class. To narrow the list:

| Control | Options |
| --- | --- |
| Filters (left side) | **Class**, **Departure time** (Early morning, Morning, Afternoon, Night) and **Train type**, with a count for each |
| Sort by | Departure (earliest), Arrival (earliest), Duration (shortest), Fare (lowest) |

Click a train's name to see its full route: every stop with arrival, departure, halt and distance.

## 4. Checking availability

Click a class on a train card. RailBook shows live availability for each **quota**:

| Quota | Who it is for |
| --- | --- |
| General | Everyone |
| Tatkal | Last-minute bookings. Opens the day before the journey (see [section 10](#10-tatkal-and-the-waiting-room)) and costs extra. |
| Ladies | Women travellers |
| Senior citizen | Senior citizens |

What the status means:

| Status | Meaning |
| --- | --- |
| **Available 42** | 42 confirmed berths left |
| **RAC 6** | Reservation Against Cancellation. You get a shared side berth to sit on and may be upgraded to a full berth. |
| **WL 12** | Waiting list. You get a seat only if others cancel. |
| **Regret** | Full. The waiting list is closed too. |

Click **Book** next to the quota you want.

## 5. Booking

On **Passenger details**:

1. Add up to **6 passengers** (4 for Tatkal) with **+ Add passenger**. Each needs:
   - a name
   - an age (5 or older; children under 5 travel free without a ticket)
   - a gender
   - a berth preference, if any: lower, middle, upper, side lower, side upper, window, middle or aisle
2. Optionally tick **Book only if confirmed berths are available**. RailBook then refuses the booking instead of putting anyone on RAC or the waiting list.
3. Check the fare summary (base fare, plus the Tatkal charge on Tatkal) and click **Continue to payment**.

RailBook now **holds your berths for 10 minutes**, and you get a 10-digit **PNR**. A countdown shows how long you have left to pay.

## 6. Paying

A secure Razorpay window opens with UPI, cards and net banking. The demo runs in **test mode**, so no real money moves:

| Method | Test details |
| --- | --- |
| Card | `5267 3181 8797 5449`, any future expiry date, CVV `123`, OTP `1234` |
| UPI | `success@razorpay` succeeds; `failure@razorpay` fails |

After you pay, the page shows **Confirming your payment…** for a second or two, then the ticket.

- **Closed the window or the payment failed?** Open the booking from **My bookings** and pay again before the countdown ends.
- **Changed your mind?** Click **Cancel and release seats**. Nothing is charged, and the berths go back to other travellers.
- **The countdown ended?** The booking shows **Hold expired**. Book again.

If the server has no Razorpay keys, a simple RailBook **Test payment** page appears instead, with buttons for success and failure.

## 7. Your ticket

A confirmed ticket shows:

- the PNR, train, journey date, route, class and quota
- **for each passenger:** booking status, current status, and coach, seat and berth. For example, `CNF · C3 / 14 / Window side`.
- the fare paid, plus any refunds and cancellations

**Print ticket** opens a clean, printable version. A confirmation email is also sent. When you run RailBook locally, emails go to Mailpit at `http://localhost:8025`.

Passengers on RAC or the waiting list move up automatically when others cancel, and their status on the ticket updates.

## 8. My bookings and cancelling

**My bookings** lists your bookings, newest first. Each shows its status:

- **Awaiting payment**: pay before the countdown ends
- **Confirmed**
- **Cancelled**
- **Hold expired**
- **Released**

Open a booking to see it in full.

**To cancel:**

1. On a confirmed booking, tick the passengers to cancel under **Passengers to cancel**. You can cancel some passengers or all of them.
2. RailBook shows the cancellation charge and the refund for each passenger before you confirm.
3. Click **Cancel selected**. The refund goes back to the original payment method automatically, and the booking shows the refunded amount.

## 9. PNR status

Open **PNR status**, type the 10-digit PNR and click **Check status**. This works without signing in, so you can share a PNR with family. For privacy, passenger names, ages and the fare are hidden here.

## 10. Tatkal and the waiting room

- Tatkal opens **one day before the journey**: **10:00** for AC classes and **11:00** for non-AC classes (India time).
- Before that, the Tatkal quota shows **Opens** with the opening date and time.
- Because many people book at that moment, RailBook uses a fair **waiting room**:
  1. When you book during the opening rush, you go to the waiting room automatically.
  2. You see **Your position**, how many people are ahead of you and the **Estimated wait**. Keep the page open; it updates by itself.
  3. When it's your turn you are **Admitted** and taken back to finish your booking. The admission is valid only for a few minutes.
  4. **Leave the queue** gives up your place.

On the local demo the waiting room can be left open all day so you can try it at any time.

## 11. Admin panel

Admins see **Admin** in the top bar. Sign in as `admin@railbook.demo` to try it.

| Page | What you can do |
| --- | --- |
| **Overview** | See total and today's bookings and revenue, a 14-day bookings and revenue chart, bookings by status, passengers by CNF/RAC/WL, and the top trains |
| **Bookings** | Search by PNR, train number, name or email; filter by status; open any booking to see passengers, fare and cancellations |
| **Payments** | Every payment and refund, with status, order and transaction ids; collected, refunded and net totals |
| **Users** | Search accounts; **make admin** or **remove admin**; unlock a locked account. You can't remove your own admin access. |
| **Trains** | The timetable: every train with its route, running days, stops, distance and classes |

A new role takes effect within 15 minutes, or immediately after that user signs in again.

## 12. Problems and fixes

| What you see | What to do |
| --- | --- |
| The site doesn't open | The AWS demo is stopped. Ask the owner to run *Power → start*, then use the new link. |
| "Email or password is incorrect" | Check the email. Demo accounts use `Demo@2026`. |
| "Account locked" | Wait 15 minutes, or ask an admin to unlock it under **Admin → Users**. |
| "Too many requests" or a rate-limit message | You clicked too fast. Wait a few seconds and try again. |
| Hold expired | The 10-minute payment window ended. Search and book again. |
| Tatkal shows "Opens …" | Come back at 10:00 (AC) or 11:00 (non-AC) on the day before the journey. |
| Payment done but the ticket still says awaiting payment | Wait a few seconds and refresh. Confirmation is processed in the background. |
| A demo login fails just after starting | The demo accounts are created when the server starts. Wait a minute. |
