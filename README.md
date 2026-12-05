# Anaya 3D Prints store

The application is an ASP.NET Core MVC store using SQLite, Stripe Checkout and
SMTP. It requires the .NET 10 SDK and persistent storage for the database and
customer uploads.

## Before deployment

- In Azure Portal, create a **Linux Web App** targeting .NET 10 on a Basic
  App Service plan, after checking the price for your region. Use Deployment
  Center to connect the GitHub repository and select the deployment branch.
  Keep the app at one instance while it uses SQLite and in-memory sessions.
- **Revoke and replace the previously committed Stripe test secret and SMTP
  password.** Removing them from configuration does not revoke them or remove
  them from Git history, existing clones, or cached deployments. Review account
  activity and follow the providers' incident-response guidance.
- Store replacement credentials in the hosting provider's secret manager, not
  in the repository. Set `StripeSettings__SecretKey`, `Stripe__WebhookSecret`,
  `EmailSettings__Username`, `EmailSettings__Password`, and
  `EmailSettings__SenderEmail`. Configure `EmailSettings__Host` and
  `EmailSettings__Port` for the SMTP provider. Set
  `EmailSettings__QuoteRequestRecipient` to the shop mailbox for request
  notifications (defaults to the sender address). Monitor application logs
  for email failures; submitted requests remain available in the admin page.
- Set `Store__PublicOrigin` to the canonical HTTPS origin of the site, without a
  path for custom-quote payment links. Cart Stripe Checkout return URLs use the
  current request host and scheme. Configure a real HTTPS endpoint and a
  restrictive `AllowedHosts` value. Behind Azure or another reverse proxy,
  configure trusted forwarded headers so `Request.Scheme` and `Request.Host`
  reflect the public HTTPS address; do not trust forwarded headers from
  arbitrary clients.
- Configure `Admin__Username` and `Admin__PasswordHash` using a secret manager.
  There is no default admin login. On an interactive terminal generate a hash
  with `dotnet run --project ThreeDPrintStore --no-launch-profile -- --generate-admin-password-hash`;
  the password is not echoed. Keep the hash and password private. Admin login is
  at `/Account/Login`.
- Apply the EF Core migrations to a persistent SQLite database before running
  the app, using the matching `dotnet-ef` tool and
  `dotnet ef database update --project ThreeDPrintStore`. Set
  `ConnectionStrings__DefaultConnection` to the persistent database location.
  Test migrations and backups before applying them to a production database.
- For Azure App Service on Linux, set `Store__DataDirectory` to
  `/home/site/data` and ensure App Service persistent home storage is enabled.
  The application creates the directory, places private uploads and
  Data Protection keys there, and relocates a relative SQLite `Data Source`
  there. An absolute SQLite path supplied through app settings is used as-is.
  Persist and back up this data before accepting orders.
- For a first Azure deployment, `Store__ApplyMigrationsOnStartup=true` applies
  the EF Core migrations before the app begins serving requests. Use one app
  instance, verify the migration and backups, then turn this setting off. For
  local deployments, use `dotnet ef database update --project ThreeDPrintStore`.
- In Azure App Service Configuration, add the app settings listed above,
  including `Store__DataDirectory=/home/site/data`,
  `Store__PublicOrigin=https://your-domain`, and a specific `AllowedHosts`
  value. Add secrets in App Service settings (or a linked Key Vault), never
  GitHub workflow files or the repository. After the app passes test-mode
  checkout, add the custom domain in App Service and configure the Cloudflare
  DNS record and HTTPS mode for that hostname.
- Keep this SQLite/in-memory-session deployment to one App Service instance.
  Cart sessions are in memory, and SQLite is not a suitable shared database for
  a scaled-out web app. Use a distributed session store and a managed database
  before scaling out.
- Configure a Stripe webhook for `/api/webhook/stripe` and supply its signing
  secret. Set the endpoint's API version to the version expected by the
  installed Stripe SDK (`StripeConfiguration.ApiVersion`, currently
  `2026-10-28.endive` for Stripe.net 53.1.0); otherwise valid
  events can be rejected. Review and update this setting when upgrading the
  SDK, and monitor and retry failed webhook deliveries. Verify checkout,
  paid-event handling, email, and the admin workflow with Stripe test mode
  before accepting real payments.

Custom quotes: request notifications list the details and whether files were
uploaded; download files securely from the admin request page. Review the
customer's permission confirmation and its UTC timestamp in the request or
notification; older requests may not have a recorded confirmation. Review the
request and enter slicer inputs to generate a quote. **Send Quote to Customer** creates one
order for the request (quote price, the optional $10 Premium Cache Drop, and
the standard US shipping rate) and emails
a private payment link (`/Quote/PayQuote`). Sending again re-emails the same link.
Payment is confirmed by the same Stripe webhook as cart orders, and the order then
follows the normal flow below. Older premium quote orders without the add-on in
their stored totals are blocked from checkout and require manual reconciliation.

Fulfilment: on the admin **Orders** page, export orders to ship as CSV and import
it into Stamps.com to print labels, then enter the carrier and tracking number
and mark the order shipped (the customer is emailed a tracking link). Mark it
delivered when it arrives, or cancel and fully refund before shipping. Customers
can look up status at `/Track` with their order number and checkout email. Set
`SiteUrl` to include that link in shipment emails.

The discounted local-delivery option is also unavailable until address
eligibility can be reliably verified; standard US shipping remains available.
Cart checkout reuses an open payment session for the same browser and order.
After payment is confirmed, starting another order requires an explicit action.
This protection depends on a persistent browser cookie and does not prevent
duplicate purchases from another browser or device, or after cookies are cleared.
HTTPS and persistent ASP.NET Core data-protection keys are required.
On the first cart visit, a cookie-free page uses the browser Web Locks API to
serialize initialization across cooperating tabs on the same origin. It checks
that the identity and session cookies were accepted before loading the cart.
JavaScript, cookies, HTTPS, and a browser supporting Web Locks are required;
initialization fails closed otherwise. This coordination does not cover separate
browser profiles, isolated storage partitions, non-cooperating clients, cookies
cleared during initialization, or all races in ordinary session cart mutations.
Do not treat it as protection against duplicate purchases across those boundaries.
Initialization does not rewrite a populated session, but starting a new or
expired session concurrently with cart changes outside this flow can still race;
avoid cart mutations until initialization completes.
Initialization retains the previous session-derived identity when an existing
session survives without its identity cookie. Before deploying this change,
drain old application instances and in-flight responses: the old cart page can
still set an identity cookie, so an old delayed response could overwrite a
newer identity. Reconcile open checkouts if that cannot be guaranteed.

If a checkout's creation outcome cannot be resolved within Stripe's
idempotency window, checkout remains unavailable rather than risking a second
payment. Investigate and reconcile the order and Stripe activity before taking
manual action. Sessions created before the checkout-protection migration cannot
be linked to the new browser identity: reconcile outstanding payments and
sessions before deployment.

## Data protection and backups

Customer models and reference images are stored in `ThreeDPrintStore/App_Data/Uploads`
and must reside on persistent, access-controlled storage. The application blocks
public access to legacy `wwwroot/uploads` files, but previously committed files
may still be present in Git history, clones, and deployments. Review those
files and arrange a secure migration and any history cleanup with the repository
owner. Do not copy customer data into the repository.
When migrating legacy files, preserve database-referenced filenames from both
`wwwroot/uploads` and `wwwroot/uploads/references`, check for filename
collisions without overwriting, and verify authorized downloads before removing
public deployment copies. Older absolute paths from another host may require
manual mapping.

Schedule encrypted, access-controlled backups of both the SQLite database and
private uploads, and periodically test restoration. Use SQLite's online
backup facility or stop writes before taking a filesystem copy; copying only the
database file while it is active can produce an inconsistent backup. Retain
and protect ASP.NET Core data-protection keys across restarts and instances.
Configure backup scheduling, retention and monitoring in the deployment
environment; this repository does not provision them.

## Development

Run the app with `dotnet run --project ThreeDPrintStore`. Admin cookies require
HTTPS. Set development secrets using .NET user secrets or environment
variables, never committed configuration. Run the regression tests with
`dotnet test ThreeDPrintStore.Tests`.