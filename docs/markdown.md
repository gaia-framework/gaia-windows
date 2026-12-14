# Native Markdown rendering

GAIA Windows formats completed assistant text and saved replies with `GaiaDesktop.WinUI.Controls.MarkdownRenderer`. The control owns its WinUI elements. Markdig 1.6.0 supplies the Markdown syntax tree. TextMateSharp 2.0.5 supplies grammar-based syntax highlighting. The controls project's ThirdPartyNotices directory includes notices for the parser, grammar engine and shell grammar.

## Using the control in WinUI

Reference `GaiaDesktop.WinUI.Controls.csproj` and import `using:GaiaDesktop.WinUI.Controls` in XAML. Provide an enclosing scroll viewport for virtualization. The GAIA chat timeline supplies one. An unconstrained static host can realize the whole document.

The chat timeline virtualizes messages. Inside a message, the renderer measures all blocks for replies of up to 16,384 UTF-16 code units and 96 blocks. That keeps the height stable when a live preview becomes formatted text. Crossing either limit switches the inner list to a virtualized stack.

```xml
<controls:MarkdownRenderer
    Text="{x:Bind ViewModel.Answer, Mode=OneWay}"
    IsStreaming="{x:Bind ViewModel.IsStreaming, Mode=OneWay}"
    IsTextSelectionEnabled="True"
    LinkInvoked="OnMarkdownLinkInvoked" />
```

During a stream, assign the accumulated source to `Text`. The control coalesces updates over 50 ms and realizes selectable plain-text chunks near the viewport. Set `IsStreaming` to false to parse the final snapshot on a worker thread. Recycled controls discard superseded work. Only visible formatted blocks and a small scroll buffer acquire native controls. Large fenced blocks, paragraphs and table rows support chunking. Tables with more than twelve columns use successive column groups with their corresponding headers.

The host handles `LinkInvoked` and receives a validated absolute HTTP, HTTPS or mailto URI. Relative and unsupported destinations retain their labels. Images display alt text and raw HTML displays as text. Selection works within each native text block or cell. GAIA's **Copy message text** action copies the entire original answer, including offscreen content.

Code blocks have a language label and a keyboard-accessible **Copy code** button. An unlabeled block displays **Plain text**. Copy includes the entire logical code body, including offscreen lines, indentation, trailing whitespace and original line endings. WinUI briefly displays the result of the clipboard write. Inline code stays within its paragraph.

Code bodies are selectable native text from their first layout. By default, a visible completed fence with a recognized language can acquire syntax colors. Set `IsSyntaxHighlightingEnabled="False"` to use the plain presentation. After higher-priority input and layout work, WinUI checks that the fence is still visible and requests colors from a background worker. TextMateSharp loads grammar dependencies as needed and returns compact UTF-16 token ranges. WinUI applies ranges of the same color together. Continuations of a fence share lexical state, including multiline strings and comments. Windows contrast themes use the system foreground.

Coloring is bounded to 65,536 UTF-16 code units per fence, 2,048 lines and 4,096 UTF-16 code units per line, with additional time and token limits. Unknown languages, `text` fences and fences beyond the limits remain readable and copyable. See the third-party notices in the controls project for the grammar and engine sources.

GAIA's assistant message templates enable `RenderNestedMarkdownDocuments`. When a completed, top-level `markdown` or `md` fence wraps a document with recognizable inner code samples, chat displays the document and gives each sample its own Copy button. This includes the common generated README that uses triple backticks for both its wrapper and its Bash examples. A fenced Markdown sample with no inner code retains its source toolbar. The reusable control defaults to standard Markdig behavior. Streaming and **Copy message text** use the original reply.

In chat, the card fits the widest rendered content in the reply, including offscreen text, code toolbars, list indentation and table columns. The host still caps the card at 900 DIPs and the available window width. A single ordinary row uses its native desired size. For a longer document, the control displays the initial native layout while a worker measures the formatted runs with DirectWrite. The card can adjust once when the measurement arrives. Its final width is independent of scroll position. Streaming reuses the widths of completed text chunks. For tables, every row uses the maximum width of each column across its table. Narrow windows preserve small columns and wrap wider ones. Updating column widths preserves the native text controls and their selection.

The presenter sets spacing between neighboring blocks. A top-level section heading has 20 effective pixels above it and 8 before the following paragraph. Adjacent ordinary paragraphs get 10 and consecutive list items get 4. A numbered list reserves a marker column appropriate to its widest ordinal. Instructions, wrapped lines and nested code cards begin at the same body column, including when a continuation scrolls into view. Continuation chunks and table body rows meet without extra vertical gaps.


## Running the native fixtures

On Windows with the .NET 10 SDK, run the renderer fixture from the repository root:

```powershell
dotnet run --project tools/markdown-acceptance/MarkdownAcceptance.csproj -c Release -p:Platform=x64
```

To exercise the production chat templates at different widths, use the isolated chat host:

```powershell
$widthProps = (Resolve-Path tools/markdown-chat-width/ChatWidth.props).Path
dotnet build src/GaiaDesktop.WinUI/GaiaDesktop.WinUI.csproj -c Release -r win-x64 -p:Platform=x64 "-p:DirectoryBuildPropsPath=$widthProps"
& ./tools/markdown-chat-width/bin/net10.0-windows10.0.22621.0/win-x64/GaiaDesktop.WinUI.exe
```
