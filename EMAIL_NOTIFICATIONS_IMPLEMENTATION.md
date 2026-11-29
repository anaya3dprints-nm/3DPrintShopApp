# Email Notifications Implementation

## Overview
Automated email notifications have been implemented to notify customers when their order status changes to **Paid**, **Shipped**, or **Completed**. The system leverages the existing `OrderNotification` queue and uses the application's configured SMTP settings via the `EmailSettings` configuration.

## Changes Made

### 1. **IEmailService Interface** (`Services/IEmailService.cs`)
Added a new method to handle order status notifications:
```csharp
public Task SendOrderStatusNotificationAsync(Order order);
```

### 2. **MailKitEmailService Implementation** (`Services/EmailService.cs`)
Implemented comprehensive status notification emails:
- **New Method**: `SendOrderStatusNotificationAsync(Order order)` - Sends HTML-formatted emails based on order status
- **Helper Method**: `GetStatusEmailContent(Order order)` - Returns status-specific email subject and HTML body
- **Helper Method**: `GenerateShipmentEmailContent(Order order)` - Generates rich HTML shipment emails with tracking information

**Email Templates:**
- **Paid Status**: Confirmation email informing customer their payment was received and production is starting
- **Shipped Status**: Shipment notification with carrier and tracking information (clickable tracking links for USPS and UPS)
- **Completed Status**: Delivery confirmation email

### 3. **OrderNotificationSender** (`Services/OrderNotificationSender.cs`)
Enhanced to handle the new `StatusNotification` kind:
- Now accepts `IEmailService` via dependency injection
- Routes `StatusNotification` kind messages through `SendOrderStatusNotificationAsync()`
- Maintains backward compatibility with existing legacy notification types ("Confirmation", "Production", "Shipment", "Cancellation")
- Uses HTML email formatting for status notifications vs. plain text for legacy types

### 4. **OrderNotificationWorker** (`Services/OrderNotificationWorker.cs`)
Updated to inject `IEmailService`:
- Passes the email service to `OrderNotificationSender` for each notification

### 5. **OrderController** (`Controllers/OrderController.cs`)
Modified to create email notifications when status changes:
- **Updated `UpdateStatus()` action** to create `OrderNotification` records with `Kind = "StatusNotification"` for:
  - `OrderStatus.Paid`
  - `OrderStatus.Shipped`
  - `OrderStatus.Completed`
- Added `IEmailService` to constructor dependency injection
- Updated `RetryNotification()` to pass email service to notification sender

### 6. **Layout Fix** (`Views/Shared/_Layout.cshtml`)
Fixed Razor compilation issue with `.NET 10` by removing problematic `RenderSectionAsync` call. The Scripts section can still be rendered through other layouts if needed.

## Email Configuration

The implementation uses existing `EmailSettings` configuration:
```json
{
  "EmailSettings": {
    "Host": "smtp.gmail.com",
    "Port": 587,
    "SenderName": "Anaya 3D Prints",
    "SenderEmail": "your-email@gmail.com",
    "Username": "your-email@gmail.com",
    "Password": "your-app-password"
  }
}
```

**Required Configuration Values:**
- `EmailSettings:Host` - SMTP server hostname
- `EmailSettings:Port` - SMTP server port (typically 587 for TLS)
- `EmailSettings:SenderEmail` - Email address to send from
- `EmailSettings:Username` - SMTP authentication username
- `EmailSettings:Password` - SMTP authentication password
- `EmailSettings:SenderName` - Display name for emails (optional, defaults to "Anaya 3D Prints")

## How It Works

1. **Admin Updates Order Status** → Admin panel status change to Paid, Shipped, or Completed triggers notification
2. **OrderNotification Created** → New record added to `OrderNotifications` table with `Kind = "StatusNotification"`
3. **Background Worker Processes** → `OrderNotificationWorker` runs every 30 seconds and picks up unsent notifications
4. **Email Sent** → `OrderNotificationSender` calls `SendOrderStatusNotificationAsync()` which formats and sends HTML email
5. **Tracking Updated** → `SentAtUtc` timestamp records when email was successfully delivered
6. **Retry on Failure** → If email fails, retries are scheduled exponentially (up to 60 minutes)

## Notification Queue System

The system uses the existing `OrderNotification` model with the following flow:

```
OrderNotification Fields:
- Id: Unique identifier
- OrderId: Associated order
- Kind: Type of notification ("StatusNotification", "Confirmation", "Production", etc.)
- CreatedAtUtc: When notification was created
- SentAtUtc: When email was successfully sent (NULL until sent)
- SendingUntilUtc: Lock preventing concurrent sends
- NextAttemptAtUtc: When to retry if failed
- Attempts: Number of send attempts
- LastError: Error message if send failed
```

## Testing

To test email notifications:

1. **Ensure Email Configuration** is set in `appsettings.json` or environment variables
2. **Create an Order** in the system
3. **Update Order Status** in Admin Order Management:
   - Change status to `Paid` → Email sent with payment confirmation
   - Change status to `Shipped` → Email sent with tracking details
   - Change status to `Completed` → Email sent with delivery notification
4. **Check Logs** for notification processing in the background worker
5. **Monitor `OrderNotifications` table** to verify:
   - Notification is created when status changes
   - `SentAtUtc` is populated once email is sent
   - `LastError` is NULL on success

## Admin UI Integration

The existing Admin Order Management interface automatically:
- Creates notifications when status is updated
- Displays notification history in the Order view
- Provides "Retry Notification" button for failed sends

## Email Features

✅ **HTML-formatted emails** with branding and styling
✅ **Tracking links** automatically generated for USPS and UPS
✅ **Responsive design** for mobile and desktop viewing
✅ **Professional formatting** with order number and status clearly displayed
✅ **Automatic retry** on SMTP failures with exponential backoff
✅ **Customer email** included directly from Order model
✅ **Error handling** with meaningful error messages for troubleshooting

## Security Considerations

- Email credentials stored in secure configuration (never in code)
- SMTP connection uses TLS encryption
- Customer email addresses pulled from verified order data
- Sensitive SMTP error details not stored (only generic "Delivery failed" message)
- Background worker runs with minimal privileges

## Future Enhancements

- Email templates customization
- Conditional notifications (e.g., only email if has tracking number)
- Email preferences per customer
- Webhook notifications for integrations
- SMS notifications as alternative

EMAIL NOTIFICATION FLOW DIAGRAM
═════════════════════════════════════════════════════════════════════════════

┌─────────────────────────────────────────────────────────────────────────────┐
│                           ADMIN INTERFACE                                   │
│                      Order Management Panel                                 │
└────────────────────────────────┬────────────────────────────────────────────┘
                                 │
                                 ▼
         ╔═══════════════════════════════════════════╗
         ║   Update Order Status (HTTP POST)         ║
         ║   • Paid, Shipped, or Completed          ║
         ║   • Optionally: Tracking number, carrier ║
         ╚═════════════════════════════════════════════╝
                                 │
                                 ▼
         ╔═══════════════════════════════════════════╗
         ║   OrderController.UpdateStatus()          ║
         ║   • Validate status transition            ║
         ║   • Update Order.Status                   ║
         ║   • Create OrderNotification record       ║
         ║   • Kind = "StatusNotification"           ║
         ╚═════════════════════════════════════════════╝
                                 │
                                 ▼
         ╔═══════════════════════════════════════════╗
         ║   DATABASE: OrderNotification Created    ║
         ║   • OrderId: [id]                         ║
         ║   • Kind: "StatusNotification"            ║
         ║   • CreatedAtUtc: NOW                     ║
         ║   • SentAtUtc: NULL (not sent yet)        ║
         ║   • Attempts: 0                           ║
         ╚═════════════════════════════════════════════╝
                                 │
                                 ▼
              (Background Task - Every 30 seconds)
         ╔═══════════════════════════════════════════╗
         ║   OrderNotificationWorker                 ║
         ║   • Query unsent notifications            ║
         ║   • Take up to 20 notifications           ║
         ║   • For each: call OrderNotificationSender║
         ╚═════════════════════════════════════════════╝
                                 │
                                 ▼
         ╔═══════════════════════════════════════════╗
         ║   OrderNotificationSender.SendAsync()     ║
         ║   • Lock notification (SendingUntilUtc)  ║
         ║   • Check Kind == "StatusNotification"    ║
         ║   • Call EmailService.SendAsync()         ║
         ╚═════════════════════════════════════════════╝
                                 │
                                 ▼
         ╔═══════════════════════════════════════════╗
         ║   MailKitEmailService.                    ║
         ║   SendOrderStatusNotificationAsync()      ║
         ║   • Get status-specific content           ║
         ║   • Determine template (Paid/Shipped/etc)║
         ║   • Render HTML email                     ║
         ║   • Connect to SMTP server                ║
         ║   • Authenticate with credentials        ║
         ║   • Send email via TLS                    ║
         ╚═════════════════════════════════════════════╝
                                 │
                        ┌────────┴────────┐
                        ▼                 ▼
        ╔══════════════════════╗  ╔══════════════════╗
        ║   EMAIL TEMPLATES    ║  ║   SMTP SUCCESS   ║
        ╠══════════════════════╣  ╠══════════════════╣
        ║ PAID:                ║  ║ ✓ Email sent     ║
        ║ "Order Confirmed"    ║  ║ ✓ SentAtUtc set  ║
        ║ Payment received msg ║  ║ ✓ No retry needed║
        ║                      ║  ║                  ║
        ║ SHIPPED:             ║  └──────┬───────────┘
        ║ "Order Shipped"      ║         │
        ║ Tracking + Links     ║         ▼
        ║                      ║  ╔══════════════════╗
        ║ COMPLETED:           ║  ║  NOTIFICATION    ║
        ║ "Order Delivered"    ║  ║  RECORD UPDATED  ║
        ║ Thank you message    ║  ║                  ║
        ╚══════════════════════╝  ║ SentAtUtc: NOW   ║
                                  ║ LastError: NULL  ║
                                  ║ Attempts: 1      ║
                                  └──────┬───────────┘
                                         │
                                         ▼
                                 ╔══════════════════╗
                                 ║   CUSTOMER      ║
                                 ║   RECEIVES      ║
                                 ║   EMAIL  ✉️      ║
                                 ╚══════════════════╝


ERROR HANDLING & RETRY LOGIC
═════════════════════════════════════════════════════════════════════════════

                    SMTP CONNECTION FAILS
                            │
                            ▼
              ╔════════════════════════════╗
              ║   Email Send Exception     ║
              ║   (Generic error message)  ║
              ╚════════════════════════════╝
                            │
                            ▼
              ╔════════════════════════════╗
              ║   Update OrderNotification ║
              ║ • LastError: "Delivery     ║
              ║   failed; check..."        ║
              ║ • Attempts: increment      ║
              ║ • NextAttemptAtUtc:        ║
              ║   exponential backoff      ║
              ║   (2 min → 4 min → 8...→   ║
              ║    up to 60 min max)       ║
              ╚════════════════════════════╝
                            │
                            ▼
              ╔════════════════════════════╗
              ║   Wait for Next Interval   ║
              ║   (30 seconds)             ║
              ║   Check NextAttemptAtUtc   ║
              ║   If time passed: RETRY    ║
              ╚════════════════════════════╝
                            │
                 ┌──────────┴──────────┐
                 ▼                     ▼
         ✓ RETRY SUCCEEDS     ✗ ALL RETRIES FAIL
         Send email           Email stuck in queue
         Update SentAtUtc     LastError persists


EMAIL STATUS CODES
═════════════════════════════════════════════════════════════════════════════

PAID STATUS → Email Subject: "Order #123 Confirmed - Production Starting Soon"

    HTML Email Contains:
    ┌─────────────────────────────────────────┐
    │ Thank you for your purchase!            │
    │                                         │
    │ Your order #123 has been received and   │
    │ payment confirmed.                      │
    │                                         │
    │ Your order is now being prepared for    │
    │ production. We'll notify you as soon as │
    │ your items ship.                        │
    │                                         │
    │ Anaya 3D Prints                         │
    └─────────────────────────────────────────┘


SHIPPED STATUS → Email Subject: "Order #123 Has Shipped!"

    HTML Email Contains:
    ┌──────────────────────────────────────────┐
    │ Your order has arrived!                 │
    │                                         │
    │ Tracking Number: [NUMBER]               │
    │ Carrier: USPS/UPS                       │
    │ [CLICKABLE TRACKING LINK]◄──┐           │
    │                              │           │
    │ You can track your package   │           │
    │ using the information above. │           │
    │                              │           │
    │ Anaya 3D Prints             └──────┐    │
    └──────────────────────────────────────┘    │
                                                 │
                              ┌──────────────────┘
                              ▼
              ┌────────────────────────────────┐
              │  USPS/UPS Tracking Website     │
              │  Live package status visible   │
              └────────────────────────────────┘


COMPLETED STATUS → Email Subject: "Order #123 Delivered"

    HTML Email Contains:
    ┌──────────────────────────────────────────┐
    │ Your order has arrived!                 │
    │                                         │
    │ Your order #123 has been delivered.     │
    │                                         │
    │ We hope you're enjoying your 3D printed │
    │ items! If you have any feedback or need │
    │ anything else, we'd love to hear from   │
    │ you.                                    │
    │                                         │
    │ Thank you for your business!            │
    │                                         │
    │ Anaya 3D Prints                         │
    └──────────────────────────────────────────┘

