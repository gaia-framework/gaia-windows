# .NET SDK HTTP method reference

Use this directory of TypeScript client methods, .NET async operations and low-level request builders when porting a GAIA integration. For the complete list of HTTP verbs and routes, see the XML summaries in the [generated request builders](../src/Gaia.Sdk/Protocol/Requests.g.cs). For authentication, uploads and streaming examples, see [the SDK guide](../src/Gaia.Sdk/README.md).

- JSON records, URL-encoded forms and multipart uploads have named .NET types. A file upload accepts a factory so an authenticated retry can open fresh content. Operations accepting several content types or raw binary accept an HTTP content factory.
- JSON alternatives, including nested alternatives, expose the original JSON and typed variant accessors. Unspecified and provider-defined fields can be inspected with `JsonElement`. Documented string enums use strings on the wire. The backend validates constraints such as allowed values and field combinations.
- Download, event-stream and mixed-format operations return a caller-owned `HttpResponseMessage`. Disable automatic redirects on the supplied HTTP handler to inspect a redirect. Operations with a JSON success and a redirect expose both through `RedirectOrJson<T>`. The run helpers also support polling, an async event sequence and create-and-read-result flows. A missing terminal event yields no final result. The entry-recording helper verifies the session and entry before copying bounded audio into a caller-owned stream.
- The table identifies equivalent HTTP operations. Some Node methods unwrap envelopes, supply defaults or fall back for older servers. When calling the protocol client directly, use the documented wire envelope. The .NET domain APIs and workflows supply their own conveniences. Browser cookies and WebAuthn ceremonies belong to their host.

To regenerate, run `yarn openapi:generate` in the Framework checkout and pass its `packages/backend-core/build/openapi/openapi.json` to both commands below from the Windows repository root.

```powershell
$spec = '../gaia-framework/packages/backend-core/build/openapi/openapi.json'
python -B eng/generate-sdk-requests.py $spec
./eng/test-sdk-package.ps1 -OpenApiDocument $spec
```

The package test discovers the public operations in a freshly restored standalone consumer and round-trips the supplied JSON examples through its request and response types.

## Compatibility with SDK 4.11

The second positional argument to `ListVoiceSessionsAsync` is still the history cursor. Use a named filter to list only calls waiting on input.

```csharp
var pending = await client.ListVoiceSessionsAsync(conversationId, pendingOnly: "true", before: cursor);
```

The clone authorization method accepts both a typed request and the existing dictionary format. Activity plan helpers retain their earlier names even when the specification lists additional alternatives. Older servers may include queue and processing fields in an execution response. Treat those fields as optional.

## Activity and delegated goals

Use [ActivityClient](../src/Gaia.Sdk/README.md#activity-and-delegated-work) for the signed-in owner. Use `ActivityRequests` for the low-level builders. `GaiaProtocolClient` exposes the corresponding typed operations with the `Async` suffix.

| TypeScript ActivityClient | .NET ActivityClient | Request builder |
| --- | --- | --- |
| `summary`, `list` | `SummaryAsync`, `ListAsync` | `GetActivitySummary`, `ListActivity` |
| `continuity`, `updateContinuity` | `GetContinuityAsync`, `UpdateContinuityAsync` | `GetActivityContinuity`, `UpdateActivityContinuity` |
| `capabilities` | `CapabilitiesAsync` | `GetDelegationCapabilities` |
| `policy`, `updatePolicy` | `SetFrozenAsync`, `SetPolicyAsync` | `SetDelegationPolicy` |
| `appointments` | `AppointmentsAsync` | `ListDelegationAppointments` |
| `propose`, `start` | `ProposeAsync`, `StartAsync` | `ProposeDelegation`, `StartDelegation` |
| `get`, `command` | `GetAsync`, `CommandAsync` | `GetDelegation`, `CommandDelegation` |
| `select` | `SelectLinkAsync`, `SelectPlanAsync` | `SelectActivityContext` |
| `resolve`, `clear` | `ResolveAsync`, `ClearAsync` | `ResolveActivityContext`, `ClearActivityContext` |
| `share`, `claim`, `revoke` | `ShareAsync`, `ClaimAsync`, `RevokeAsync` | `ShareDelegation`, `ClaimDelegation`, `RevokeDelegation` |

## Contextual previews

All three calls take a reviewed continuity revision and its original destination. Use the corresponding domain object to express an alternative or to review a draft. The protocol client uses the method named by the request builder with the `Async` suffix.

| Domain method | Request builder |
| --- | --- |
| `InsightsClient.GetNextActionAsync` | `InsightsRequests.RecommendNextAction` |
| `InsightsClient.CompareForecastAsync` | `InsightsRequests.ComparePlanningScenario` |
| `ActivityClient.GetAdviceAsync` | `ActivityRequests.GetDelegationAdvice` |

## Computers and workspace desktops

Use `ComputersClient` for inventory, paging, placement details, personal Computer selection, preferences and lifecycle operations. Supply the same operation ID when recovering a lifecycle request. Pass the selected Computer in `CreateRunRequestDto.ComputerId` and any retained workspace IDs in `WorkspaceIds`.

`WorkspaceGuiClient` exposes inspection, takeover and handback, input, drag samples, receipt recovery, performance and screenshots. Keep the original view, epoch and operation ID when checking an uncertain input. To watch video, dispose the session returned by `OpenVideoAsync` when the view closes. HTTPS returns the negotiated VP8 stream in `Frames`. LiveKit returns the room grant in `Grant`; disconnect the player as soon as `AuthorizationEnded` is cancelled. The SDK monitors the authorization stream for heartbeat loss and closure. Pass `allowLiveKit: false` to request HTTPS only.

The Computers additions and generated protocol client were checked against the backend document from Framework PR #2966. Both domain clients are registered by the SDK's dependency-injection extension.

## Workflows

`WorkflowsClient` provides draft, version, execution, trigger, approval and history operations. Use `ListPageAsync` and `ExecutionPageAsync` for cursor-based listings. The wire-level `GaiaProtocolClient` and `WorkflowsRequests` provide the corresponding versioned HTTP operations. The workflow GitHub picker uses `GetLinkedGithubAppInstallationsAsync` and `GetGithubAppRepositoriesAsync` on `IntegrationsClient`.

## HTTP methods

<details>
<summary>AdminClient (19)</summary>

| TypeScript method | C# protocol method or workflow | Request builder |
| --- | --- | --- |
| `createBotService` | `AdminCreateBotServiceAsync` | `AdministrationRequests.AdminCreateBotService` |
| `listUsers` | `AdminListUsersAsync` | `AdministrationRequests.AdminListUsers` |
| `getUser` | `AdminGetUserAsync` | `AdministrationRequests.AdminGetUser` |
| `createUser` | `AdminCreateUserAsync` | `AdministrationRequests.AdminCreateUser` |
| `setUserRole` | `AdminUpdateUserRoleAsync` | `AdministrationRequests.AdminUpdateUserRole` |
| `deleteUser` | `AdminDeleteUserAsync` | `AdministrationRequests.AdminDeleteUser` |
| `listAllowedUsers` | `AdminListAllowedUsersAsync` | `AdministrationRequests.AdminListAllowedUsers` |
| `addAllowedUser` | `AdminAddAllowedUserAsync` | `AdministrationRequests.AdminAddAllowedUser` |
| `removeAllowedUser` | `AdminRemoveAllowedUserAsync` | `AdministrationRequests.AdminRemoveAllowedUser` |
| `listApiKeys` | `AdminListApiKeysAsync` | `AdministrationRequests.AdminListApiKeys` |
| `createApiKey` | `AdminCreateApiKeyAsync` | `AdministrationRequests.AdminCreateApiKey` |
| `listBotServices` | `AdminListBotServicesAsync` | `AdministrationRequests.AdminListBotServices` |
| `deleteBotService` | `AdminDeleteBotServiceAsync` | `AdministrationRequests.AdminDeleteBotService` |
| `listRecoveryRequests` | `AdminListAccessRecoveryRequestsAsync` | `AdministrationRequests.AdminListAccessRecoveryRequests` |
| `approveRecoveryRequest` | `AdminApproveAccessRecoveryAsync` | `AdministrationRequests.AdminApproveAccessRecovery` |
| `rejectRecoveryRequest` | `AdminRejectAccessRecoveryAsync` | `AdministrationRequests.AdminRejectAccessRecovery` |
| `getOperationsStatus` | `AdminGetOperationsStatusAsync` | `AdministrationRequests.AdminGetOperationsStatus` |
| `rotateBotServiceKey` | `AdminRotateBotServiceKeyAsync` | `AdministrationRequests.AdminRotateBotServiceKey` |
| `revokeApiKey` | `AdminRevokeApiKeyAsync` | `AdministrationRequests.AdminRevokeApiKey` |

</details>

<details>
<summary>AssistantsClient (5)</summary>

| TypeScript method | C# protocol method or workflow | Request builder |
| --- | --- | --- |
| `getAssistants` | `ListAssistantsAsync` | `AssistantsRequests.ListAssistants` |
| `getAssistant` | `GetAssistantAsync` | `AssistantsRequests.GetAssistant` |
| `createAssistant` | `CreateAssistantAsync` | `AssistantsRequests.CreateAssistant` |
| `deleteAssistant` | `DeleteAssistantAsync` | `AssistantsRequests.DeleteAssistant` |
| `updateAssistant` | `UpdateAssistantAsync` | `AssistantsRequests.UpdateAssistant` |

</details>

<details>
<summary>AuthClient (47)</summary>

| TypeScript method | C# protocol method or workflow | Request builder |
| --- | --- | --- |
| `getCapabilities` | `AuthGetCapabilitiesAsync` | `AuthenticationRequests.AuthGetCapabilities` |
| `createGoogleChallenge` | `AuthCreateGoogleChallengeAsync` | `AuthenticationRequests.AuthCreateGoogleChallenge` |
| `completeGoogle` | `AuthCompleteGoogleChallengeAsync` | `AuthenticationRequests.AuthCompleteGoogleChallenge` |
| `consumeGoogleRedirectResult` | `AuthConsumeGoogleRedirectResultAsync` | `AuthenticationRequests.AuthConsumeGoogleRedirectResult` |
| `loginWithMsal` | `AuthVerifyMicrosoftIdentityAsync` | `AuthenticationRequests.AuthVerifyMicrosoftIdentity` |
| `loginWithCredentials` | `AuthLoginWithEmailAsync` | `AuthenticationRequests.AuthLoginWithEmail` |
| `startPasskeyLogin` | `AuthStartPasskeyLoginAsync` | `AuthenticationRequests.AuthStartPasskeyLogin` |
| `completePasskeyLogin` | `AuthCompletePasskeyLoginAsync` | `AuthenticationRequests.AuthCompletePasskeyLogin` |
| `completeTotpLogin` | `AuthCompleteTotpLoginAsync` | `AuthenticationRequests.AuthCompleteTotpLogin` |
| `getTotpStatus` | `AuthGetTotpStatusAsync` | `AuthenticationRequests.AuthGetTotpStatus` |
| `startTotpEnrollment` | `AuthStartTotpEnrollmentAsync` | `AuthenticationRequests.AuthStartTotpEnrollment` |
| `completeTotpEnrollment` | `AuthCompleteTotpEnrollmentAsync` | `AuthenticationRequests.AuthCompleteTotpEnrollment` |
| `disableTotp` | `AuthDisableTotpAsync` | `AuthenticationRequests.AuthDisableTotp` |
| `regenerateTotpRecoveryCodes` | `AuthRegenerateTotpRecoveryCodesAsync` | `AuthenticationRequests.AuthRegenerateTotpRecoveryCodes` |
| `startTotpStepUp` | `AuthStartTotpStepUpAsync` | `AuthenticationRequests.AuthStartTotpStepUp` |
| `completeTotpStepUp` | `AuthCompleteTotpStepUpAsync` | `AuthenticationRequests.AuthCompleteTotpStepUp` |
| `logout` | `LogoutAsync` | `AuthenticationRequests.AuthLogout` |
| `forgotPassword` | `AuthRequestPasswordResetAsync` | `AuthenticationRequests.AuthRequestPasswordReset` |
| `resetPassword` | `AuthResetPasswordAsync` | `AuthenticationRequests.AuthResetPassword` |
| `startSelfServiceVerification` | `AuthStartSelfServiceVerificationAsync` | `AuthenticationRequests.AuthStartSelfServiceVerification` |
| `completeMsalSelfServiceVerification` | `AuthCompleteMicrosoftSelfServiceVerificationAsync` | `AuthenticationRequests.AuthCompleteMicrosoftSelfServiceVerification` |
| `startPasskeyEnrollment` | `AuthStartPasskeyEnrollmentAsync` | `AuthenticationRequests.AuthStartPasskeyEnrollment` |
| `completePasskeyEnrollment` | `AuthCompletePasskeyEnrollmentAsync` | `AuthenticationRequests.AuthCompletePasskeyEnrollment` |
| `startPasskeyStepUp` | `AuthStartPasskeyStepUpAsync` | `AuthenticationRequests.AuthStartPasskeyStepUp` |
| `completePasskeyStepUp` | `AuthCompletePasskeyStepUpAsync` | `AuthenticationRequests.AuthCompletePasskeyStepUp` |
| `createIdentityLinkToken` | `AuthCreateIdentityLinkTokenAsync` | `AuthenticationRequests.AuthCreateIdentityLinkToken` |
| `completeMsalLink` | `AuthCompleteMicrosoftIdentityLinkAsync` | `AuthenticationRequests.AuthCompleteMicrosoftIdentityLink` |
| `completeExternalIdentityClaim` | `AuthCompleteExternalIdentityClaimAsync` | `AuthenticationRequests.AuthCompleteExternalIdentityClaim` |
| `completeExternalIdentityUnlink` | `AuthCompleteExternalIdentityUnlinkAsync` | `AuthenticationRequests.AuthCompleteExternalIdentityUnlink` |
| `completeCliOAuthAuthorization` | `OauthCompleteAuthorizationAsync` | `OAuthRequests.OauthCompleteAuthorization` |
| `exchangeOAuthToken` | `OauthExchangeTokenAsync` | `OAuthRequests.OauthExchangeToken` |
| `createHostedPasskeyAccountAccess` | `AuthCreateHostedPasskeyAccountAccessAsync` | `AuthenticationRequests.AuthCreateHostedPasskeyAccountAccess` |
| `startHostedPasskeyAccountAccess` | `AuthStartHostedPasskeyAccountAccessAsync` | `AuthenticationRequests.AuthStartHostedPasskeyAccountAccess` |
| `completeHostedPasskeyAccountAccess` | `AuthCompleteHostedPasskeyAccountAccessAsync` | `AuthenticationRequests.AuthCompleteHostedPasskeyAccountAccess` |
| `completeGoogleHostedLink` | `AuthCompleteGoogleHostedLinkAsync` | `AuthenticationRequests.AuthCompleteGoogleHostedLink` |
| `completeGoogleNativeLink` | `AuthCompleteGoogleNativeLinkAsync` | `AuthenticationRequests.AuthCompleteGoogleNativeLink` |
| `completeAppleNativeLink` | `AuthCompleteAppleNativeLinkAsync` | `AuthenticationRequests.AuthCompleteAppleNativeLink` |
| `revokeOAuthToken` | `OauthRevokeTokenAsync` | `OAuthRequests.OauthRevokeToken` |
| `getCurrentSession` | `AuthGetCurrentSessionAsync` | `AuthenticationRequests.AuthGetCurrentSession` |
| `listSessions` | `AuthListSessionsAsync` | `AuthenticationRequests.AuthListSessions` |
| `revokeSession` | `AuthRevokeSessionAsync` | `AuthenticationRequests.AuthRevokeSession` |
| `revokeOtherSessions` | `AuthRevokeOtherSessionsAsync` | `AuthenticationRequests.AuthRevokeOtherSessions` |
| `revokeAllSessions` | `AuthRevokeAllSessionsAsync` | `AuthenticationRequests.AuthRevokeAllSessions` |
| `startCliOperationAuthorization` | `OauthStartOperationAuthorizationAsync` | `OAuthRequests.OauthStartOperationAuthorization` |
| `getCliOperationAuthorization` | `OauthGetOperationAuthorizationAsync` | `OAuthRequests.OauthGetOperationAuthorization` |
| `completeCliOperationAuthorization` | `OauthCompleteOperationAuthorizationAsync` | `OAuthRequests.OauthCompleteOperationAuthorization` |
| `exchangeCliOperationAuthorization` | `OauthExchangeOperationAuthorizationAsync` | `OAuthRequests.OauthExchangeOperationAuthorization` |

</details>

<details>
<summary>CodeReviewsClient (8)</summary>

| TypeScript method | C# protocol method or workflow | Request builder |
| --- | --- | --- |
| `listInstallations` | `CodeReviewListInstallationsAsync` | `CodeReviewRequests.CodeReviewListInstallations` |
| `reconcileInstallations` | `CodeReviewReconcileInstallationsAsync` | `CodeReviewRequests.CodeReviewReconcileInstallations` |
| `listAccessibleRepositories` | `CodeReviewListAccessibleRepositoriesAsync` | `CodeReviewRequests.CodeReviewListAccessibleRepositories` |
| `listRepositories` | `CodeReviewListRepositoriesAsync` | `CodeReviewRequests.CodeReviewListRepositories` |
| `saveRepository` | `CodeReviewSaveRepositoryAsync` | `CodeReviewRequests.CodeReviewSaveRepository` |
| `listReviews` | `CodeReviewListReviewsAsync` | `CodeReviewRequests.CodeReviewListReviews` |
| `cancel` | `CodeReviewCancelAsync` | `CodeReviewRequests.CodeReviewCancel` |
| `rerun` | `CodeReviewRerunAsync` | `CodeReviewRequests.CodeReviewRerun` |

</details>

<details>
<summary>ConnectedDevicesClient (25)</summary>

| TypeScript method | C# protocol method or workflow | Request builder |
| --- | --- | --- |
| `createLocalAgentSession` | `CreateLocalAgentSessionAsync` | `LocalAgentSessionsRequests.CreateLocalAgentSession` |
| `listLocalAgentSessions` | `ListLocalAgentSessionsAsync` | `LocalAgentSessionsRequests.ListLocalAgentSessions` |
| `getLocalAgentSession` | `GetLocalAgentSessionAsync` | `LocalAgentSessionsRequests.GetLocalAgentSession` |
| `disconnectLocalAgentSession` | `DisconnectLocalAgentSessionAsync` | `LocalAgentSessionsRequests.DisconnectLocalAgentSession` |
| `deleteLocalAgentSession` | `DeleteLocalAgentSessionAsync` | `LocalAgentSessionsRequests.DeleteLocalAgentSession` |
| `listDevices` | `ListConnectedDevicesAsync` | `ConnectedDevicesRequests.ListConnectedDevices` |
| `createEnrollment` | `CreateDeviceEnrollmentAsync` | `ConnectedDevicesRequests.CreateDeviceEnrollment` |
| `listEnrollments` | `ListDeviceEnrollmentsAsync` | `ConnectedDevicesRequests.ListDeviceEnrollments` |
| `revokeEnrollment` | `RevokeDeviceEnrollmentAsync` | `ConnectedDevicesRequests.RevokeDeviceEnrollment` |
| `listDeviceRuntimes` | `ListDeviceRuntimesAsync` | `ConnectedDevicesRequests.ListDeviceRuntimes` |
| `listEventRules` | `ListDeviceEventRulesAsync` | `ConnectedDevicesRequests.ListDeviceEventRules` |
| `createEventRule` | `CreateDeviceEventRuleAsync` | `ConnectedDevicesRequests.CreateDeviceEventRule` |
| `updateEventRule` | `UpdateDeviceEventRuleAsync` | `ConnectedDevicesRequests.UpdateDeviceEventRule` |
| `deleteEventRule` | `DeleteDeviceEventRuleAsync` | `ConnectedDevicesRequests.DeleteDeviceEventRule` |
| `getDevice` | `GetConnectedDeviceAsync` | `ConnectedDevicesRequests.GetConnectedDevice` |
| `updateDevice` | `UpdateConnectedDeviceAsync` | `ConnectedDevicesRequests.UpdateConnectedDevice` |
| `disconnectDevice` | `DisconnectConnectedDeviceAsync` | `ConnectedDevicesRequests.DisconnectConnectedDevice` |
| `revokeDevice` | `RevokeConnectedDeviceAsync` | `ConnectedDevicesRequests.RevokeConnectedDevice` |
| `deleteDevice` | `DeleteConnectedDeviceAsync` | `ConnectedDevicesRequests.DeleteConnectedDevice` |
| `rotateDeviceCredential` | `RotateOwnedDeviceCredentialAsync` | `ConnectedDevicesRequests.RotateOwnedDeviceCredential` |
| `listConnections` | `ListDeviceConnectionsAsync` | `ConnectedDevicesRequests.ListDeviceConnections` |
| `listAudit` | `ListDeviceAuditAsync` | `ConnectedDevicesRequests.ListDeviceAudit` |
| `listCommands` | `ListFleetDeviceCommandsAsync` | `ConnectedDevicesRequests.ListFleetDeviceCommands` |
| `listDeviceCommands` | `ListDeviceCommandsAsync` | `ConnectedDevicesRequests.ListDeviceCommands` |
| `listEvents` | `ListFleetDeviceEventsAsync` | `ConnectedDevicesRequests.ListFleetDeviceEvents` |

</details>

<details>
<summary>ConversationsClient (10)</summary>

| TypeScript method | C# protocol method or workflow | Request builder |
| --- | --- | --- |
| `getConversations` | `ListConversationsAsync` | `ConversationsRequests.ListConversations` |
| `getRecallPreference` | `GetConversationRecallPreferencesAsync` | `ConversationsRequests.GetConversationRecallPreferences` |
| `updateRecallPreference` | `UpdateConversationRecallPreferencesAsync` | `ConversationsRequests.UpdateConversationRecallPreferences` |
| `createConversation` | `CreateConversationAsync` | `ConversationsRequests.CreateConversation` |
| `getConversationById` | `GetConversationAsync` | `ConversationsRequests.GetConversation` |
| `updateConversation` | `UpdateConversationAsync` | `ConversationsRequests.UpdateConversation` |
| `updateConversationModel` | `UpdateConversationModelAsync` | `ConversationsRequests.UpdateConversationModel` |
| `deleteConversation` | `DeleteConversationAsync` | `ConversationsRequests.DeleteConversation` |
| `clearConversationContext` | `ClearConversationContextAsync` | `ConversationsRequests.ClearConversationContext` |
| `markConversationRead` | `MarkConversationReadAsync` | `ConversationsRequests.MarkConversationRead` |

</details>

<details>
<summary>EmbeddingsClient (10)</summary>

| TypeScript method | C# protocol method or workflow | Request builder |
| --- | --- | --- |
| `uploadDocument` | `UploadKnowledgeDocumentAsync` | `EmbeddingsRequests.UploadKnowledgeDocument` |
| `listDocuments` | `ListKnowledgeDocumentsAsync` | `EmbeddingsRequests.ListKnowledgeDocuments` |
| `moveDocument` | `MoveKnowledgeDocumentAsync` | `EmbeddingsRequests.MoveKnowledgeDocument` |
| `downloadDocument` | `DownloadKnowledgeDocumentAsync` | `EmbeddingsRequests.DownloadKnowledgeDocument` |
| `retryDocument` | `RetryKnowledgeDocumentAsync` | `EmbeddingsRequests.RetryKnowledgeDocument` |
| `deleteDocument` | `DeleteKnowledgeDocumentAsync` | `EmbeddingsRequests.DeleteKnowledgeDocument` |
| `listImports` | `ListKnowledgeImportsAsync` | `EmbeddingsRequests.ListKnowledgeImports` |
| `deleteImport` | `DeleteKnowledgeImportAsync` | `EmbeddingsRequests.DeleteKnowledgeImport` |
| `createEmbedding` | `CreateEmbeddingsAsync` | `EmbeddingsRequests.CreateEmbeddings` |
| `search` | `SearchEmbeddingsAsync` | `EmbeddingsRequests.SearchEmbeddings` |

</details>

<details>
<summary>ExternalIdentitiesClient (3)</summary>

| TypeScript method | C# protocol method or workflow | Request builder |
| --- | --- | --- |
| `exchangeSession` | `AuthExchangeExternalUserSessionAsync` | `AuthenticationRequests.AuthExchangeExternalUserSession` |
| `createClaimToken` | `AuthCreateExternalIdentityClaimAsync` | `AuthenticationRequests.AuthCreateExternalIdentityClaim` |
| `createUnlinkToken` | `AuthCreateExternalIdentityUnlinkAsync` | `AuthenticationRequests.AuthCreateExternalIdentityUnlink` |

</details>

<details>
<summary>ImagesClient (3)</summary>

| TypeScript method | C# protocol method or workflow | Request builder |
| --- | --- | --- |
| `editImage` | `EditImagesAsync` | `ImagesRequests.EditImages` |
| `getEditingCapabilities` | `GetImageEditCapabilitiesAsync` | `ImagesRequests.GetImageEditCapabilities` |
| `generateImage` | `GenerateImagesAsync` | `ImagesRequests.GenerateImages` |

</details>

<details>
<summary>IntegrationsClient (29)</summary>

| TypeScript method | C# protocol method or workflow | Request builder |
| --- | --- | --- |
| `listMcpEndpoints` | `IntegrationsListMcpEndpointsAsync` | `IntegrationsRequests.IntegrationsListMcpEndpoints` |
| `saveMcpEndpoint` | `IntegrationsSaveMcpEndpointAsync` | `IntegrationsRequests.IntegrationsSaveMcpEndpoint` |
| `removeMcpEndpoint` | `IntegrationsDeleteMcpEndpointAsync` | `IntegrationsRequests.IntegrationsDeleteMcpEndpoint` |
| `listPersonalMcpServers` | `IntegrationsListPersonalMcpAsync` | `IntegrationsRequests.IntegrationsListPersonalMcp` |
| `startPersonalMcpConnection` | `IntegrationsStartPersonalMcpAsync` | `IntegrationsRequests.IntegrationsStartPersonalMcp` |
| `completePersonalMcpConnection` | `IntegrationsCompletePersonalMcpAsync` | `IntegrationsRequests.IntegrationsCompletePersonalMcp` |
| `disconnectPersonalMcpServer` | `IntegrationsDisconnectPersonalMcpAsync` | `IntegrationsRequests.IntegrationsDisconnectPersonalMcp` |
| `listMicrosoftAccounts` | `MicrosoftIntegrationsListAccountsAsync` | `IntegrationsRequests.MicrosoftIntegrationsListAccounts` |
| `startMicrosoftConnection` | `MicrosoftIntegrationsStartOAuthAsync` | `IntegrationsRequests.MicrosoftIntegrationsStartOAuth` |
| `getMicrosoftTransaction` | `MicrosoftIntegrationsGetTransactionAsync` | `IntegrationsRequests.MicrosoftIntegrationsGetTransaction` |
| `setMicrosoftCapabilities` | `MicrosoftIntegrationsSetCapabilitiesAsync` | `IntegrationsRequests.MicrosoftIntegrationsSetCapabilities` |
| `setMicrosoftDefault` | `MicrosoftIntegrationsSetDefaultAsync` | `IntegrationsRequests.MicrosoftIntegrationsSetDefault` |
| `disconnectMicrosoftAccount` | `MicrosoftIntegrationsDisconnectAsync` | `IntegrationsRequests.MicrosoftIntegrationsDisconnect` |
| `listIntegrationCalendars` | `GoogleIntegrationsListCalendarsAsync` | `IntegrationsRequests.GoogleIntegrationsListCalendars` |
| `setPreferredIntegrationCalendar` | `GoogleIntegrationsSetPreferredCalendarAsync` | `IntegrationsRequests.GoogleIntegrationsSetPreferredCalendar` |
| `downloadMicrosoftFile` | `MicrosoftIntegrationsDownloadAsync` | `IntegrationsRequests.MicrosoftIntegrationsDownload` |
| `listGoogleAccounts` | `GoogleIntegrationsListAccountsAsync` | `IntegrationsRequests.GoogleIntegrationsListAccounts` |
| `startGoogleConnection` | `GoogleIntegrationsStartOAuthAsync` | `IntegrationsRequests.GoogleIntegrationsStartOAuth` |
| `getGoogleTransaction` | `GoogleIntegrationsGetTransactionAsync` | `IntegrationsRequests.GoogleIntegrationsGetTransaction` |
| `setGoogleCapabilities` | `GoogleIntegrationsSetCapabilitiesAsync` | `IntegrationsRequests.GoogleIntegrationsSetCapabilities` |
| `setGoogleDefault` | `GoogleIntegrationsSetDefaultAsync` | `IntegrationsRequests.GoogleIntegrationsSetDefault` |
| `disconnectGoogleAccount` | `GoogleIntegrationsDisconnectAsync` | `IntegrationsRequests.GoogleIntegrationsDisconnect` |
| `downloadGoogleFile` | `GoogleIntegrationsDownloadAsync` | `IntegrationsRequests.GoogleIntegrationsDownload` |
| `listAvailable` | `IntegrationsListAvailableAsync` | `IntegrationsRequests.IntegrationsListAvailable` |
| `listConnected` | `IntegrationsListConnectedAsync` | `IntegrationsRequests.IntegrationsListConnected` |
| `disconnect` | `IntegrationsDeleteAsync` | `IntegrationsRequests.IntegrationsDelete` |
| `setPrimary` | `IntegrationsSetPrimaryAsync` | `IntegrationsRequests.IntegrationsSetPrimary` |
| `listGitHubAppInstallations` | `IntegrationsListGithubAppInstallationsAsync` | `IntegrationsRequests.IntegrationsListGithubAppInstallations` |
| `linkGitHubAppInstallation` | `IntegrationsLinkGithubAppInstallationAsync` | `IntegrationsRequests.IntegrationsLinkGithubAppInstallation` |

</details>

<details>
<summary>MediaClient (6)</summary>

| TypeScript method | C# protocol method or workflow | Request builder |
| --- | --- | --- |
| `listMedia` | `ListMediaAsync` | `MediaRequests.ListMedia` |
| `getMedia` | `GetMediaAsync` | `MediaRequests.GetMedia` |
| `downloadImage` | `DownloadMediaImageAsync` | `MediaRequests.DownloadMediaImage` |
| `addToLibrary` | `AddMediaToLibraryAsync` | `MediaRequests.AddMediaToLibrary` |
| `removeFromLibrary` | `RemoveMediaFromLibraryAsync` | `MediaRequests.RemoveMediaFromLibrary` |
| `deleteMedia` | `DeleteMediaAsync` | `MediaRequests.DeleteMedia` |

</details>

<details>
<summary>MemoriesClient (6)</summary>

| TypeScript method | C# protocol method or workflow | Request builder |
| --- | --- | --- |
| `list` | `ListMemoriesAsync` | `MemoriesRequests.ListMemories` |
| `create` | `CreateMemoryAsync` | `MemoriesRequests.CreateMemory` |
| `move` | `MoveMemoryToProjectAsync` | `MemoriesRequests.MoveMemoryToProject` |
| `update` | `UpdateMemoryAsync` | `MemoriesRequests.UpdateMemory` |
| `delete` | `DeleteMemoryAsync` | `MemoriesRequests.DeleteMemory` |
| `clear` | `ClearMemoriesAsync` | `MemoriesRequests.ClearMemories` |

</details>

<details>
<summary>MessagesClient (1)</summary>

| TypeScript method | C# protocol method or workflow | Request builder |
| --- | --- | --- |
| `getMessagesByConversationId` | `ListConversationMessagesAsync` | `ConversationsRequests.ListConversationMessages` |

</details>

<details>
<summary>ModelsClient (1)</summary>

| TypeScript method | C# protocol method or workflow | Request builder |
| --- | --- | --- |
| `getModels` | `ListModelsAsync` | `ModelsRequests.ListModels` |

</details>

<details>
<summary>NotificationsClient (16)</summary>

| TypeScript method | C# protocol method or workflow | Request builder |
| --- | --- | --- |
| `getPushConfig` | `NotificationsGetPushConfigAsync` | `NotificationsRequests.NotificationsGetPushConfig` |
| `listPushEndpoints` | `NotificationsListPushEndpointsAsync` | `NotificationsRequests.NotificationsListPushEndpoints` |
| `registerPushEndpoint` | `NotificationsRegisterPushEndpointAsync` | `NotificationsRequests.NotificationsRegisterPushEndpoint` |
| `unregisterPushEndpoint` | `NotificationsUnregisterPushEndpointAsync` | `NotificationsRequests.NotificationsUnregisterPushEndpoint` |
| `unregisterPushEndpointByDevice` | `NotificationsUnregisterPushDeviceAsync` | `NotificationsRequests.NotificationsUnregisterPushDevice` |
| `getNotificationPreferences` | `NotificationsGetPreferencesAsync` | `NotificationsRequests.NotificationsGetPreferences` |
| `updateNotificationPreferences` | `NotificationsUpdatePreferencesAsync` | `NotificationsRequests.NotificationsUpdatePreferences` |
| `listNotifications` | `NotificationsListAsync` | `NotificationsRequests.NotificationsList` |
| `getNotification` | `NotificationsGetAsync` | `NotificationsRequests.NotificationsGet` |
| `createNotification` | `NotificationsCreateAsync` | `NotificationsRequests.NotificationsCreate` |
| `updateNotification` | `NotificationsUpdateAsync` | `NotificationsRequests.NotificationsUpdate` |
| `markNotificationRead` | `NotificationsMarkReadAsync` | `NotificationsRequests.NotificationsMarkRead` |
| `markAllNotificationsRead` | `NotificationsMarkAllReadAsync` | `NotificationsRequests.NotificationsMarkAllRead` |
| `markNotificationUnread` | `NotificationsMarkUnreadAsync` | `NotificationsRequests.NotificationsMarkUnread` |
| `archiveNotification` | `NotificationsArchiveAsync` | `NotificationsRequests.NotificationsArchive` |
| `deleteNotification` | `NotificationsDeleteAsync` | `NotificationsRequests.NotificationsDelete` |

</details>

<details>
<summary>ProjectsClient (6)</summary>

| TypeScript method | C# protocol method or workflow | Request builder |
| --- | --- | --- |
| `list` | `ListProjectsAsync` | `ProjectsRequests.ListProjects` |
| `get` | `GetProjectAsync` | `ProjectsRequests.GetProject` |
| `create` | `CreateProjectAsync` | `ProjectsRequests.CreateProject` |
| `update` | `UpdateProjectAsync` | `ProjectsRequests.UpdateProject` |
| `delete` | `DeleteProjectAsync` | `ProjectsRequests.DeleteProject` |
| `moveConversation` | `MoveProjectConversationAsync` | `ProjectsRequests.MoveProjectConversation` |

</details>

<details>
<summary>PromptsClient (5)</summary>

| TypeScript method | C# protocol method or workflow | Request builder |
| --- | --- | --- |
| `getPrompts` | `ListPromptsAsync` | `PromptsRequests.ListPrompts` |
| `getPrompt` | `GetPromptAsync` | `PromptsRequests.GetPrompt` |
| `createPrompt` | `CreatePromptAsync` | `PromptsRequests.CreatePrompt` |
| `updatePrompt` | `UpdatePromptAsync` | `PromptsRequests.UpdatePrompt` |
| `deletePrompt` | `DeletePromptAsync` | `PromptsRequests.DeletePrompt` |

</details>

<details>
<summary>RealtimeClient (3)</summary>

| TypeScript method | C# protocol method or workflow | Request builder |
| --- | --- | --- |
| `getProviders` | `ListRealtimeProvidersAsync` | `RealtimeRequests.ListRealtimeProviders` |
| `getEphemeralSessionToken` | `CreateRealtimeSessionAsync` | `RealtimeRequests.CreateRealtimeSession` |
| `startSession` | `ExchangeRealtimeSdpAsync` | `RealtimeRequests.ExchangeRealtimeSdp` |

</details>

<details>
<summary>RealtimeMediaClient (14)</summary>

| TypeScript method | C# protocol method or workflow | Request builder |
| --- | --- | --- |
| `capabilities` | `GetRealtimeMediaCapabilitiesAsync` | `RealtimeMediaRequests.GetRealtimeMediaCapabilities` |
| `createSession` | `CreateRealtimeMediaSessionAsync` | `RealtimeMediaRequests.CreateRealtimeMediaSession` |
| `listSessions` | `ListRealtimeMediaSessionsAsync` | `RealtimeMediaRequests.ListRealtimeMediaSessions` |
| `getSession` | `GetRealtimeMediaSessionAsync` | `RealtimeMediaRequests.GetRealtimeMediaSession` |
| `stopSession` | `StopRealtimeMediaSessionAsync` | `RealtimeMediaRequests.StopRealtimeMediaSession` |
| `createViewerGrant` | `CreateRealtimeMediaViewerGrantAsync` | `RealtimeMediaRequests.CreateRealtimeMediaViewerGrant` |
| `startRecording` | `StartRealtimeMediaRecordingAsync` | `RealtimeMediaRequests.StartRealtimeMediaRecording` |
| `listRecordings` | `ListRealtimeMediaRecordingsAsync` | `RealtimeMediaRequests.ListRealtimeMediaRecordings` |
| `getRecording` | `GetRealtimeMediaRecordingAsync` | `RealtimeMediaRequests.GetRealtimeMediaRecording` |
| `stopRecording` | `StopRealtimeMediaRecordingAsync` | `RealtimeMediaRequests.StopRealtimeMediaRecording` |
| `captureSnapshot` | `CaptureRealtimeMediaSnapshotAsync` | `RealtimeMediaRequests.CaptureRealtimeMediaSnapshot` |
| `analyze` | `AnalyzeRealtimeMediaSessionAsync` | `RealtimeMediaRequests.AnalyzeRealtimeMediaSession` |
| `listAnalyses` | `ListRealtimeMediaAnalysesAsync` | `RealtimeMediaRequests.ListRealtimeMediaAnalyses` |
| `getAnalysis` | `GetRealtimeMediaAnalysisAsync` | `RealtimeMediaRequests.GetRealtimeMediaAnalysis` |

</details>

<details>
<summary>RunsClient (19)</summary>

| TypeScript method | C# protocol method or workflow | Request builder |
| --- | --- | --- |
| `decideCompanion` | `DecideRunCompanionAsync` | `RunsRequests.DecideRunCompanion` |
| `answerVoiceClarification` | `AnswerVoiceTaskClarificationAsync` | `VoiceSessionsRequests.AnswerVoiceTaskClarification` |
| `listRuns` | `ListRunsAsync` | `RunsRequests.ListRuns` |
| `createRun` | `CreateRunAsync` | `RunsRequests.CreateRun` |
| `getRun` | `GetRunAsync` | `RunsRequests.GetRun` |
| `getRunRecovery` | `GetRunRecoveryAsync` | `RunsRequests.GetRunRecovery` |
| `getRunResult` | `GetRunResultAsync` | `RunsRequests.GetRunResult` |
| `cancelRun` | `CancelRunAsync` | `RunsRequests.CancelRun` |
| `getRunToolResult` | `GetRunToolResultAsync` | `RunsRequests.GetRunToolResult` |
| `getRunExecutionStatus` | `GetRunExecutionStatusAsync` | `RunsRequests.GetRunExecutionStatus` |
| `getRunInspection` | `GetRunInspectionAsync` | `RunsRequests.GetRunInspection` |
| `getConversationInspection` | `GetConversationInspectionAsync` | `RunsRequests.GetConversationInspection` |
| `getRunEvaluationSample` | `GetRunEvaluationSampleAsync` | `RunsRequests.GetRunEvaluationSample` |
| `rateRun` | `SubmitRunFeedbackAsync` | `RunsRequests.RateRun` |
| `getRunExperienceConfig` | `GetRunExperienceConfigAsync` | `RunsRequests.GetRunExperienceConfig` |
| `recordRunExperience` | `ReportRunExperienceAsync`, `ReportRunExperienceBatchAsync` | `RunsRequests.RecordRunExperience` |
| `extendExecutionPolicy` | `ExtendRunExecutionPolicyAsync` | `RunsRequests.ExtendRunExecutionPolicy` |
| `extendSharedBudget` | `ExtendRunSharedBudgetAsync` | `RunsRequests.ExtendRunSharedBudget` |
| `resumeInterruptedRun` | `ResumeInterruptedRunAsync` | `RunsRequests.ResumeInterruptedRun` |
| `approveRunApproval` | `ApproveRunToolCallsAsync` | `RunsRequests.ApproveRunToolCalls` |
| `rejectRunApproval` | `RejectRunToolCallsAsync` | `RunsRequests.RejectRunToolCalls` |
| `pollRunUntilTerminal` | `RunWorkflows.PollRunUntilTerminalAsync` | `RunsRequests.GetRun` |
| `streamRunEvents` | `RunWorkflows.StreamRunEventsAsync` | `RunsRequests.StreamRunEvents` |
| `createAndPollResult` | `RunWorkflows.CreateAndPollResultAsync` | `RunsRequests.CreateRun` |
| `createAndStreamResult` | `RunWorkflows.CreateAndStreamResultAsync` | `RunsRequests.CreateRun` |

</details>

<details>
<summary>SpeechClient (4)</summary>

| TypeScript method | C# protocol method or workflow | Request builder |
| --- | --- | --- |
| `transcriptionCapabilities` | `GetTranscriptionCapabilitiesAudioAliasAsync` | `SpeechRequests.GetTranscriptionCapabilitiesAudioAlias` |
| `synthesizeSpeech` | `SynthesizeSpeechAudioAliasAsync` | `SpeechRequests.SynthesizeSpeechAudioAlias` |
| `recognizeSpeech` | `TranscribeAsync` | `SpeechRequests.RecognizeSpeechAudioAlias` |
| `streamTranscription` | `StreamTranscriptionAsync` | `SpeechRequests.RecognizeSpeechAudioAlias` |

</details>

<details>
<summary>SubagentsClient (6)</summary>

| TypeScript method | C# protocol method or workflow | Request builder |
| --- | --- | --- |
| `spawnSubagent` | `SpawnSubagentAsync` | `SubagentsRequests.SpawnSubagent` |
| `listSubagents` | `ListRunSubagentsAsync` | `SubagentsRequests.ListRunSubagents` |
| `getSubagent` | `GetSubagentAsync` | `SubagentsRequests.GetSubagent` |
| `createRun` | `CreateSubagentRunAsync` | `SubagentsRequests.CreateSubagentRun` |
| `listRuns` | `ListSubagentRunsAsync` | `SubagentsRequests.ListSubagentRuns` |
| `closeSubagent` | `CloseSubagentAsync` | `SubagentsRequests.CloseSubagent` |

</details>

<details>
<summary>TasksClient (10)</summary>

| TypeScript method | C# protocol method or workflow | Request builder |
| --- | --- | --- |
| `list` | `ListTasksAsync` | `TasksRequests.ListTasks` |
| `get` | `GetTaskAsync` | `TasksRequests.GetTask` |
| `create` | `CreateTaskAsync` | `TasksRequests.CreateTask` |
| `update` | `UpdateTaskAsync` | `TasksRequests.UpdateTask` |
| `pause` | `PauseTaskAsync` | `TasksRequests.PauseTask` |
| `resume` | `ResumeTaskAsync` | `TasksRequests.ResumeTask` |
| `cancel` | `CancelTaskAsync` | `TasksRequests.CancelTask` |
| `delete` | `DeleteTaskAsync` | `TasksRequests.DeleteTask` |
| `listExecutions` | `ListTaskExecutionsAsync` | `TasksRequests.ListTaskExecutions` |
| `getExecution` | `GetTaskExecutionAsync` | `TasksRequests.GetTaskExecution` |

</details>

<details>
<summary>ToolsClient (2)</summary>

| TypeScript method | C# protocol method or workflow | Request builder |
| --- | --- | --- |
| `listTools` | `ListToolsAsync` | `ToolsRequests.ListTools` |
| `getToolCount` | `ProtocolWorkflows.GetToolCountAsync` | `ToolsRequests.ListTools` |

</details>

<details>
<summary>UsersClient (28)</summary>

| TypeScript method | C# protocol method or workflow | Request builder |
| --- | --- | --- |
| `registerUser` | `UsersRegisterAsync` | `UsersRequests.UsersRegister` |
| `requestAccountDeletion` | `UsersRequestAccountDeletionAsync` | `UsersRequests.UsersRequestAccountDeletion` |
| `recoverAccount` | `UsersRecoverDeletedAccountAsync` | `UsersRequests.UsersRecoverDeletedAccount` |
| `resendRecoveryEmail` | `UsersResendRecoveryEmailAsync` | `UsersRequests.UsersResendRecoveryEmail` |
| `requestAccountAccessRecovery` | `UsersRequestAccessRecoveryAsync` | `UsersRequests.UsersRequestAccessRecovery` |
| `getAccountAccessRecoveryStatus` | `UsersGetAccessRecoveryStatusAsync` | `UsersRequests.UsersGetAccessRecoveryStatus` |
| `completeAccountAccessRecovery` | `UsersCompleteAccessRecoveryAsync` | `UsersRequests.UsersCompleteAccessRecovery` |
| `cancelAccountAccessRecovery` | `UsersCancelAccessRecoveryAsync` | `UsersRequests.UsersCancelAccessRecovery` |
| `getDuplicateAccountSummary` | `UsersGetDuplicateSummaryAsync` | `UsersRequests.UsersGetDuplicateSummary` |
| `resolveDuplicateAccount` | `UsersResolveDuplicateAsync` | `UsersRequests.UsersResolveDuplicate` |
| `getMe` | `GetMeAsync` | `UsersRequests.UsersGetCurrent` |
| `getAccountEmailChangeStatus` | `UsersGetAccountEmailChangeAsync` | `UsersRequests.UsersGetAccountEmailChange` |
| `requestAccountEmailChange` | `UsersRequestAccountEmailChangeAsync` | `UsersRequests.UsersRequestAccountEmailChange` |
| `resendAccountEmailChange` | `UsersResendAccountEmailChangeAsync` | `UsersRequests.UsersResendAccountEmailChange` |
| `cancelAccountEmailChange` | `UsersCancelAccountEmailChangeAsync` | `UsersRequests.UsersCancelAccountEmailChange` |
| `confirmAccountEmailChange` | `UsersConfirmAccountEmailChangeAsync` | `UsersRequests.UsersConfirmAccountEmailChange` |
| `getCustomInstructions` | `UsersGetCustomInstructionsAsync` | `UsersRequests.UsersGetCustomInstructions` |
| `replaceCustomInstructions` | `UsersReplaceCustomInstructionsAsync` | `UsersRequests.UsersReplaceCustomInstructions` |
| `streamMeEvents` | `StreamUserEventsAsync` | `UsersRequests.UsersStreamEvents` |
| `unlinkIdentity` | `UsersUnlinkIdentityAsync` | `UsersRequests.UsersUnlinkIdentity` |
| `revokeAuthenticator` | `UsersRevokeAuthenticatorAsync` | `UsersRequests.UsersRevokeAuthenticator` |
| `updateAuthenticatorNickname` | `UsersRenameAuthenticatorAsync` | `UsersRequests.UsersRenameAuthenticator` |
| `addEmailSignInMethod` | `UsersAddEmailSignInMethodAsync` | `UsersRequests.UsersAddEmailSignInMethod` |
| `changePassword` | `UsersChangePasswordAsync` | `UsersRequests.UsersChangePassword` |
| `updateProfileName` | `UsersUpdateProfileAsync` | `UsersRequests.UsersUpdateProfile` |
| `getApiKeys` | `UsersListApiKeysAsync` | `UsersRequests.UsersListApiKeys` |
| `createApiKey` | `UsersCreateApiKeyAsync` | `UsersRequests.UsersCreateApiKey` |
| `revokeApiKey` | `UsersRevokeApiKeyAsync` | `UsersRequests.UsersRevokeApiKey` |

</details>

<details>
<summary>VideosClient (1)</summary>

| TypeScript method | C# protocol method or workflow | Request builder |
| --- | --- | --- |
| `generateVideo` | `GenerateVideoAsync` | `VideosRequests.GenerateVideo` |

</details>

<details>
<summary>VoiceClient (6)</summary>

| TypeScript method | C# protocol method or workflow | Request builder |
| --- | --- | --- |
| `getVoices` | `ListSpeechVoicesAsync` | `VoicesRequests.ListSpeechVoices` |
| `getOwnedVoices` | `ListOwnedSpeechVoicesAsync` | `VoicesRequests.ListOwnedSpeechVoices` |
| `getCloningCapabilities` | `GetCloningCapabilitiesAsync` | `VoicesRequests.GetVoiceCloningCapabilities` |
| `deleteVoice` | `DeleteOwnedSpeechVoiceAsync` | `VoicesRequests.DeleteOwnedSpeechVoice` |
| `cloneVoice` | `CloneSpeechVoiceAsync` | `VoicesRequests.CloneSpeechVoice` |
| `createVoice` | `CloneSpeechVoiceAsync` | `VoicesRequests.CloneSpeechVoice` |

</details>

<details>
<summary>VoiceSessionsClient (11)</summary>

| TypeScript method | C# protocol method or workflow | Request builder |
| --- | --- | --- |
| `decideCompanion` | `DecideVoiceCompanionAsync` | `VoiceSessionsRequests.DecideVoiceCompanion` |
| `getModels` | `VoiceClient.GetModelsAsync` | `VoiceSessionsRequests.ListVoiceModels` |
| `getSession` | `GetVoiceSessionAsync` | `VoiceSessionsRequests.GetVoiceSession` |
| `answerRequest` | `AnswerVoiceRequestClarificationAsync` | `VoiceSessionsRequests.AnswerVoiceRequestClarification` |
| `cancelRequest` | `CancelVoiceRequestAsync` | `VoiceSessionsRequests.CancelVoiceRequest` |
| `listSessions` | `VoiceClient.ListSessionsAsync` | `VoiceSessionsRequests.ListVoiceSessions` |
| `getRecordings` | `GetVoiceRecordingsAsync` | `VoiceSessionsRequests.GetVoiceRecordings` |
| `getEntryReplay` | `GetVoiceEntryReplayAsync` | `VoiceSessionsRequests.GetVoiceEntryReplay` |
| `exportEntryRecording` | `ProtocolWorkflows.ExportEntryRecordingAsync` | `VoiceSessionsRequests.GetVoiceEntryReplay` |
| `exportRecordings` | `ExportVoiceRecordingsAsync` | `VoiceSessionsRequests.ExportVoiceRecordings` |
| `uploadImage` | `UploadVoiceImageAsync` | `VoiceSessionsRequests.UploadVoiceImage` |

</details>
