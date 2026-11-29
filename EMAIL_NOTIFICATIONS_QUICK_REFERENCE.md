# Email Notifications - Quick Reference

## Configuration Required

Add the following to `appsettings.json` or set as environment variables:

```json
{
  "EmailSettings": {
    "Host": "smtp.gmail.com",
    "Port": 587,
    "SenderName": "Anaya 3D Prints",
    "SenderEmail": "your-email@gmail.com",
    "Username": "your-email@gmail.com",
    "Password": "your-app-password-or-credentials"
  }
}
```

**For Gmail:**
- Use [App Password](https://myaccount.google.com/apppasswords) (not your regular password)
- Enable "Less secure app access" if using regular Gmail password
- 2FA must be enabled for app passwords

## How It Works

```
Order Status Changes (Admin Panel)
         ↓
  OrderNotification Created with Kind="StatusNotification"
         ↓
  OrderNotificationWorker (runs every 30 seconds)
         ↓
  OrderNotificationSender
         ↓
  MailKitEmailService.SendOrderStatusNotificationAsync()
         ↓
  HTML Email Sent to Customer
         ↓
  SentAtUtc populated, success logged
```

## Email Triggers

| Order Status | Email Sent | Content |
|---|---|---|
| **Paid** | ✅ Yes | Payment confirmation, production starting soon |
| **Shipped** | ✅ Yes | Tracking number, carrier, clickable tracking link |
| **Completed** | ✅ Yes | Delivery confirmation, thank you message |
| Pending Payment | ❌ No | (Initial order) |
| Processing | ❌ No | (Production state) |
| Cancelled | ❌ No | (Cancelled order) |
| Refunded | ❌ No | (Refunded order) |

## Admin Usage

1. **Open Order Management**: `/Order` (Admin only)
2. **Select an Order**
3. **Change Status** to Paid, Shipped, or Completed
4. **For Shipped status**, provide:
   - Carrier (USPS or UPS)
   - Tracking Number
5. **Submit** → Email automatically queued

## Monitoring & Troubleshooting

### View Sent Notifications
- Check `Orders.Notifications` table in database
- Look for `SentAtUtc` timestamp (NULL = not sent yet)
- Check `LastError` for failure reasons

### Manual Retry
- Admin panel has "Retry Notification" button
- Or manually update `SentAtUtc` to NULL in database
- Worker will pick up and retry next cycle

### Logs to Check
- Background worker logs: `OrderNotificationWorker`
- Look for email configuration errors
- Check SMTP authentication failures

## Email Template Customization

To modify email templates, edit in `MailKitEmailService.cs`:

```csharp
private (string subject, string htmlBody) GetStatusEmailContent(Order order)
{
    return order.Status switch
    {
        OrderStatus.Paid => (
            subject: "Your custom subject",
            htmlBody: "Your custom HTML body"
        ),
        // ... etc
    };
}
```

## Common Issues

### Emails Not Sending
- ✓ Check EmailSettings configuration is complete
- ✓ Verify SMTP credentials are correct (especially Gmail app password)
- ✓ Confirm SendingUntilUtc is NULL (not locked by another process)
- ✓ Check application logs for SMTP errors

### Tracking Links Not Working
- ✓ Only USPS and UPS carriers have auto-link generation
- ✓ Tracking number format must be valid
- ✓ Check Carriers.TrackingUrl() method for supported carriers

### Emails Sent to Wrong Address
- ✓ Verify Order.CustomerEmail is correct
- ✓ Check EmailSettings:SenderEmail is set
- ✓ Confirm Order was created with valid customer email

## Testing

```bash
# Build and run with email config
dotnet build

# Check database for notifications
# SELECT * FROM OrderNotifications WHERE SentAtUtc IS NULL;

# Manual test: Create order → Update status → Wait 30 seconds
# OrderNotificationWorker processes every 30 seconds
```

## Production Deployment

1. **Set environment variables** in your hosting provider:
   - `EmailSettings__Host`
   - `EmailSettings__Port`
   - `EmailSettings__SenderName`
   - `EmailSettings__SenderEmail`
   - `EmailSettings__Username`
   - `EmailSettings__Password`

2. **Or use Key Vault** for Azure deployments

3. **Monitor** notification queue size:
   ```sql
   SELECT COUNT(*) as pending FROM OrderNotifications 
   WHERE SentAtUtc IS NULL
   ```

4. **Set up alerts** for:
   - High error rate in LastError
   - Notifications stuck in queue (old CreatedAtUtc)
   - SMTP connection failures

## Database Schema

```sql
CREATE TABLE OrderNotifications (
    Id INTEGER PRIMARY KEY,
    OrderId INTEGER NOT NULL,
    Kind VARCHAR(30) NOT NULL,
    CreatedAtUtc DATETIME NOT NULL,
    SentAtUtc DATETIME NULL,
    SendingUntilUtc DATETIME NULL,
    NextAttemptAtUtc DATETIME NULL,
    Attempts INTEGER NOT NULL,
    LastError VARCHAR(500) NULL
);
```

## Support

For issues or questions:
1. Check `EMAIL_NOTIFICATIONS_IMPLEMENTATION.md` for detailed docs
2. Review application logs
3. Check OrderNotifications table for error details
4. Verify EmailSettings configuration
