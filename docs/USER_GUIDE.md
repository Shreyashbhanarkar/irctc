# RailBook user guide

RailBook is a train reservation system in the style of IRCTC: search trains, check live seat availability, book with Razorpay, and cancel with automatic refunds. It has a website, an Android app and an admin panel, all on the same backend.

This guide is for reviewers (HR, interviewers) and for the owner who runs the demo.

Detailed manuals: [website](MANUAL_WEB.md) · [Android app](MANUAL_MOBILE.md) · [API reference for developers](API.md).

## 1. Where to open it

| What | Where |
| --- | --- |
| Website (HTTPS) | The **App (HTTPS)** link in the latest **Power (dev on AWS)** run summary, e.g. `https://<words>.trycloudflare.com`. It changes each time the environment is started. |
| Android app | GitHub → Releases → latest `mobile-v1.0.N` → `RailBook.apk` |
| Help page | `<website>/help`: demo accounts with one-click sign-in |

## 2. Demo accounts

Every demo account uses the password **`Demo@2026`**. The accounts are re-created and unlocked each time the system starts, so they always work.

| Role | Name | Email | Use it to |
| --- | --- | --- | --- |
| Admin | Neha Kapoor | `admin@railbook.demo` | See the admin panel: dashboard, bookings, payments, users, trains |
| Traveller | Asha Verma | `traveller@railbook.demo` | Book, pay, cancel, track PNRs |
| Traveller | Rahul Mehta | `family@railbook.demo` | A second customer (group or Tatkal booking, compare accounts) |
| Traveller | QA Tester | `tester@railbook.demo` | Edge cases: failed payments, partial cancellations |

To sign in quickly:

- **Website:** open **Help** in the top bar and click **Sign in as …**.
- **App:** on the **Sign in** screen, tap a demo account under "Try a demo account".

You can also register a new account with any email and a 10-digit mobile number.

## 3. Booking a ticket (website and app)

1. **Search:** choose From and To (type a city or code, e.g. `NDLS`, `MMCT`), a date and, optionally, a class. Tap **Search trains**.
2. **Pick a train:** results show departure, arrival, duration and fare per class. Open a class to see live availability per quota:
   - **General**: normal booking.
   - **Tatkal**: opens one day before the journey, at 10:00 for AC classes and 11:00 for non-AC. At opening time you join a virtual queue and are admitted in order.
   - **Ladies** and **Senior citizen**: reserved quotas.

   Status reads `Available N`, `RAC N`, `WL N` or `Regret` (full).
3. **Passengers:** add up to 6 passengers (4 on Tatkal) with name, age, gender and berth preference. You can tick **Book only if confirmed berths are available**.
4. **Pay:** the seats are held for a few minutes while you pay. Razorpay opens with UPI, cards and net banking.
5. **Ticket:** the booking confirms within seconds and shows the PNR, coach and berth for each passenger.

### Test payments (Razorpay test mode, no real money)

| Method | Details |
| --- | --- |
| Card | `5267 3181 8797 5449`, any future expiry, CVV `123`, OTP `1234` |
| UPI | `success@razorpay` succeeds; `failure@razorpay` fails |

If the environment has no Razorpay keys, a simple **Test payment** page is used instead.

## 4. Managing bookings

- **My bookings** lists every PNR with its status: Awaiting payment, Confirmed, RAC/Waitlisted, Cancelled, Hold expired.
- **Pay later:** open an unpaid booking and pay before the countdown runs out. If it runs out, the seats are released.
- **Cancel:** on a confirmed ticket, pick one or more passengers to see the cancellation charge and the refund amount, then confirm. The refund goes back through Razorpay automatically. Waitlisted passengers move up when seats free up.
- **PNR status:** anyone can check a PNR without signing in. Passenger names are hidden there.

## 5. Admin panel (admin role only)

Sign in as `admin@railbook.demo` and open **Admin** in the top bar (website only).

| Page | What it shows |
| --- | --- |
| Overview | Total and today's bookings, revenue, a 14-day chart, bookings by status, passenger status (CNF/RAC/WL), top trains |
| Bookings | Search by PNR or train, filter by status; open a booking for passengers, fare and cancellations |
| Payments | Every payment and refund with provider and status; collected, refunded and net totals |
| Users | All accounts; make or remove admins, unlock locked accounts |
| Trains | The timetable: trains, routes, running days, classes |

Role changes apply when the user's session refreshes, within 15 minutes, or immediately after they sign in again.

## 6. Android app

1. On the phone, open the GitHub release and download `RailBook.apk`. The repository is private, so sign in to GitHub first, or download it on a PC and send it to the phone.
2. Open the file and allow **Install unknown apps** when Android asks.
3. The app uses the same accounts and bookings as the website. Its tabs are **Book**, **My bookings**, **PNR status** and **Account**.
4. **Server address:** the HTTPS link changes each time the AWS environment starts. If the app can't connect, go to **Account → Server**, paste the new link and tap **Save server**. You don't need to reinstall.

## 7. Running the demo (owner)

Everything is controlled from GitHub → **Actions → Power (dev on AWS) → Run workflow**:

| Action | Effect | Time |
| --- | --- | --- |
| `start` | Creates the AWS environment, deploys the latest images and prints the HTTPS link in the run summary | ~20 min from scratch |
| `stop` | Deletes the AWS environment so it stops costing money (images and Terraform state are kept) | ~10–15 min |

After `start`, either rebuild the APK with the new link (Actions → **Mobile APK** → Run workflow, with `api_url` set to the link) or set it in the app under **Account → Server**.

Required repository secrets: `ADMIN_EMAIL`, `ADMIN_PASSWORD` (owner's own admin), `RAZORPAY_KEY_ID`, `RAZORPAY_KEY_SECRET`.

## 8. Troubleshooting

| Problem | Fix |
| --- | --- |
| The link doesn't open | The environment is probably stopped. Run Power → `start` and use the new link. |
| The app says it can't reach the server | Set the latest link in **Account → Server**. |
| "Hold expired" | The 10-minute payment window passed. Book again. |
| A demo login fails | Wait a minute after `start` (the accounts are created at startup), or check the password `Demo@2026`. |
| Tatkal shows "Not open yet" | Tatkal opens one day before the journey at 10:00 (AC) or 11:00 (non-AC) IST. |
