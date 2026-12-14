# Circle

Local ASP.NET Core MVC demo with Identity and SQLite. Install the .NET 8 SDK. Run these commands in PowerShell from the project directory.

    $env:ADMIN_PASSWORD = Read-Host "Choose a local admin password"
    dotnet run --urls http://localhost:5103

Use at least six characters with a capital letter, lowercase letter, digit and symbol. On first setup the application creates the admin account with login admin. Later runs keep the existing password. Remove the variable after setup with Remove-Item Env:ADMIN_PASSWORD.

## Walkthrough

1. Open http://localhost:5103 and register two accounts. For each account open the confirmation URL printed in the server console and sign in. Console links are for local testing only.
2. Publish public, private and friends-only posts. Guests see only public posts. Authors see their own posts.
3. Send a request under Friends. Sign in as the recipient to accept or decline. Accepted connections work in both directions.
4. Sign in as admin and open Administration. Change a role or block an account. Affected sessions require a fresh login. You cannot change your own account here.
5. Assign Moderator to a third account. Sign in as that member to edit or hide another author's public post. Hidden posts disappear from the feed.
