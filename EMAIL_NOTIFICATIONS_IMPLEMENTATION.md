# Order Email Notifications

Order status emails are created from the admin order workflow and stored in the
existing `OrderNotifications` table. `OrderNotificationService` claims records
before sending, records delivery state and errors, and retries failed sends
using the background worker. The unique `(OrderId, Kind)` index prevents a
second notification for the same order/status.

## Status templates

| Status | Subject |
|---|---|
| Paid | `Order #{OrderId} Payment Received` |
| Processing | `Order #{OrderId} Is Being Prepared` |
| Shipped | `Order #{OrderId} Has Shipped` |
| Completed | `Order #{OrderId} Delivered` |
| Cancelled | `Order #{OrderId} Cancelled` |
| Refunded | `Order #{OrderId} Refunded` |

Shipped emails include the carrier and tracking number. USPS, UPS, and FedEx
tracking numbers link to their carrier tracking pages; other carrier names are
shown without generating a link.

## Delivery state and administration

Each notification records its `Kind`, creation and sent timestamps, attempt
count, retry time, and last error. The admin Order Details page derives delivery
state from these fields, displays the notification history, and provides a
retry action for pending or failed notifications. A repeated status submission
is a no-op and does not send another email.

The worker processes due notifications every 30 seconds. Delivery is
at-least-once: SMTP delivery and the database update cannot be committed as one
atomic transaction, so an SMTP-accepted message followed by a database failure
could be delivered again on retry.

## SMTP configuration

ASP.NET Core configuration loads environment variables by default. Configure:

- `EmailSettings__Host`
- `EmailSettings__Port`
- `EmailSettings__SenderName` (optional; defaults to `Anaya 3D Prints`)
- `EmailSettings__SenderEmail`
- `EmailSettings__Username`
- `EmailSettings__Password`

Provide credentials through the deployment platform's secret manager rather
than committing them to `appsettings.json`. Missing required values and
delivery failures are reported in notification history and application logs.

## Tests

Run the focused workflow tests:

```bash
dotnet test ThreeDPrintStore.Tests/ThreeDPrintStore.Tests.csproj --filter "FullyQualifiedName~OrderNotificationTests|FullyQualifiedName~OrderAdminTests|FullyQualifiedName~WebhookTests"
```
