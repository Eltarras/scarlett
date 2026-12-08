# Xbox account linking

Scarlett signs in to Xbox the way community tools do, not through an integration approved by Microsoft. It reads the
player's Xbox friends and Xbox achievements; it never writes anything to Xbox Live. Microsoft can stop this working at
any time. Xbox games themselves still use the Xbox app's account.

## Why not the official route

Microsoft's route for third-party apps is Xbox services through Partner Center and the GDK. That gives a title access to
its own data: the standard Xbox social graph and achievements are title-scoped, so it would not show friends' presence
in other games or the achievements of other games, which is what a launcher needs.
[Xbox social services](https://learn.microsoft.com/en-us/gaming/gdk/docs/services/community/live-social-overview?view=gdk-2610)

## How it works

1. **App registration.** Scarlett has its own app registration in Microsoft Entra: personal Microsoft accounts only,
   with "Allow public client flows" turned on, no redirect URI and no client secret. Its Application (client) ID is
   `XboxFriends.ClientId` in `Scarlett/Services/Library/XboxFriends.cs`. Client IDs aren't secret. While it is empty,
   Xbox sign-in shows as "Coming soon".
2. **Sign-in.** Device code flow with the scope `XboxLive.signin offline_access`: Scarlett shows a code to enter at
   microsoft.com/link, so it works with a controller. The refresh token is kept in Scarlett's secret store.
3. **Xbox Live tokens.** The Microsoft account token is exchanged at `user.auth.xboxlive.com` for an Xbox Live user
   token (`RpsTicket` `d=<token>`), then at `xsts.auth.xboxlive.com` for an XSTS token for `http://xboxlive.com`. The
   XSTS claims give the gamertag and XUID.
4. **Friends.** `peoplehub.xboxlive.com`, with presence, on the Friends page.
5. **Achievements.** A game's package family name is matched to its Xbox title through `titlehub.xboxlive.com`, and its
   achievements are read from `achievements.xboxlive.com`. Unlocks go into the same record as Steam's and Epic's, under
   the account `xbox:<XUID>`. While an Xbox game runs it is checked every minute. Xbox Game Bar shows its own unlock
   notification, so Scarlett's pop-up only shows for Xbox games when Achievement pop-ups is set to Always.

## Not verified yet

- That a new app registration is still allowed to request `XboxLive.signin` and get an Xbox Live user token.
- The friends and achievements answers against the real service, and Game Bar's notification on the Ally.
