# Connect to a self-hosted server

On first launch, select **Connect to a server**, enter the HTTPS GAIA website and choose **Review server**. Check the website and account server, select **Connect**, then choose **Sign in to GAIA** after restart. The browser returns to a temporary Windows loopback listener.

The server operator includes `windows` in `auth.clients.enabledNativeApps` (or `AUTH_CLIENT_ENABLED_NATIVE_APPS`). Windows confirms the issuer separately, uses PKCE and stores credentials in a distinct DPAPI-protected namespace for each confirmed selection. Sign out to change servers.

Windows checks discovery before opening the sign-in browser. If a token refresh returns HTTP 404 or 410, Windows checks discovery and retries once when the API path has moved. A path change such as `/api/v1` to `/v1` keeps the existing credential store when the selected website and issuer agree on the new path. If the website or issuer changes, use **Change server** to review the new selection.

After a browser-based Account Access flow, **Open GAIA** activates the desktop app. The temporary loopback listener handles the authentication result before the button appears. The launch link carries no account or credential data. For a side-by-side package, register a unique `gaiadesktop-<distribution>` protocol in its manifest and set `Desktop.LaunchProtocol` in its packaged configuration to match. The standard package registers `gaiadesktop`.

Microsoft account linking opens the selected GAIA website in your browser. Configure the Microsoft Entra registration for the GAIA backend and web frontend. The Windows app gets the linking URL from the server. If your server offers only native Microsoft linking, upgrade it to a version that supports hosted linking. For local development, a trusted HTTPS tunnel can expose the website and discovery endpoints. The temporary loopback listener runs on the Windows device.

## MCP servers

Open Settings → Integrations → Manage MCP servers. The Windows page lists your connected provider accounts and remote endpoints from the selected GAIA server. Add or edit endpoints in place. When the server restricts origins, choose an approved origin and enter its endpoint path. Editing replaces the enabled tools and optional token. Disconnecting or removing a connection applies to your GAIA account on every device.

Connect account opens the provider in the system browser. Register `com.gaiaframework.desktop:/oauth/mcp/callback` with the provider and configure it as `authorization.nativeRedirectUris.gaia-winui` on that GAIA MCP server. For a side-by-side package, register a unique reverse-domain OAuth scheme in its manifest, set `Desktop.McpOAuthProtocol` to that scheme, and keep the exact `:/oauth/mcp/callback` path. The existing app launch protocol is configured independently. The app verifies the return URI and pending state before completing consent with GAIA.
