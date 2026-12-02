# Xbox account linking

Deferred. Scarlett opens the Xbox app for account management today. The launcher can resume direct Xbox account linking once Microsoft confirms access for a third-party Windows handheld launcher.

## What to ask Microsoft

Ask whether Scarlett qualifies for Xbox services through Partner Center and which development program applies. Describe the app as a handheld home launcher and ask explicitly whether Microsoft can grant access to the user's friends, presence across games, and invitations for other titles. The standard Xbox social graph is title-scoped, so a working sign-in alone may not unlock these features. [Partner Center setup](https://learn.microsoft.com/nl-nl/xbox/gdk/docs/services/fundamentals/portal-config/live-setup-partner-center-partners?view=gdk-2604) · [Xbox social services](https://learn.microsoft.com/en-us/gaming/gdk/docs/services/community/live-social-overview?view=gdk-2610)

## Implementation after approval

1. Obtain the approved package identity, Xbox Title ID, Microsoft Account App ID, and Service Configuration ID from Partner Center.
2. Enable Windows PC, publish the Xbox services configuration to a development sandbox, and create an authorized test account.
3. Integrate the C# GDK Xbox account picker in Settings and test that Scarlett shows the verified gamertag on the Ally.
4. Add friends, Home activity, and invitations only within the service access Microsoft grants.

[PC GDK C# integration](https://learn.microsoft.com/en-us/gaming/gdk/docs/gdk-dev/pc-dev/tutorials/get-started-with-custom-engine/gc-get-started-with-custom-engine-pc-csharp?view=gdk-2604) · [Xbox sign-in and sandbox configuration](https://learn.microsoft.com/en-us/gaming/gdk/docs/services/develop/troubleshooting/live-troubleshoot-sandboxes?view=gdk-2604)
