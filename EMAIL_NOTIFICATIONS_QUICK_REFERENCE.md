# Email Notifications - Quick Reference

## Configuration

Set these environment variables in the deployment secret manager:

```text
EmailSettings__Host
EmailSettings__Port
EmailSettings__SenderName       # optional
EmailSettings__SenderEmail
EmailSettings__Username
EmailSettings__Password
```

ASP.NET Core maps the double underscore to configuration section separators,
so `EmailSettings__Password` is read as `EmailSettings:Password`.

## Workflow

1. An admin changes an order status in `/Order/Details/{id}`.
2. The controller creates a `Status:{OrderStatus}` notification in the existing
   `OrderNotifications` table and attempts immediate delivery.
3. `OrderNotificationService` records `Sent` or `Failed`, timestamps, attempts,
   and any error. The worker retries due notifications every 30 seconds.
4. The Order Details page shows notification history and lets an admin retry a
   pending or failed email.

Repeated submissions of the same status do not create or send duplicate
notifications. Email delivery is at-least-once because SMTP and database state
cannot be updated atomically.

## Templates

Emails are sent for Paid, Processing, Shipped, Completed, Cancelled, and
Refunded. Shipment emails include the carrier and tracking number, with links
for USPS, UPS, and FedEx. Other carriers are displayed without a link.

## Troubleshooting

- Check the delivery state and error in the Order Details notification history.
- Check application logs for SMTP failures.
- Verify all required SMTP environment variables are set.

See [EMAIL_NOTIFICATIONS_IMPLEMENTATION.md](./EMAIL_NOTIFICATIONS_IMPLEMENTATION.md)
for details.
