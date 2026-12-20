# CouchbaseInsight

A WPF desktop tool for exploring Couchbase clusters: browse collections and manage documents, infer
document schemas, inspect distinct field values, and write, save and run N1QL queries.

## The window

The app draws its own title bar. It carries the wordmark, a status chip naming the cluster you
are attached to, the toggle for the connection form, and the theme switch. Below the connection
form sit **Query**, **Schema explorer**, and **Documents**, each with its own collection selection.

**Documents.** Connecting loads the collection list. Expand or collapse each bucket and scope, and use
**Refresh** to reload the list. Select a collection to browse 50 documents
at a time, or enter an exact Couchbase document key and choose **Find**. Browsing uses SQL++ and a
suitable index. Key lookup uses the data service directly. **Table** shows the fields on the current
page, and **JSON** shows the selected document. Turn on **Allow writes** to create a document, duplicate
the selected body under a new key, or delete the selected document after confirming its key and location.

**Projects.** Select **Project → New project…** in the title bar, enter a name, and choose **Create**.
Use the project picker to switch between local workspaces. Each workspace has its own saved
connections, saved queries and Deep load checkpoints. Switching asks about unsaved query edits
and disconnects the active cluster. The app reopens the last selected project on startup.
Existing profiles and queries are available under **Default**. To rename the current project,
choose **Project → Rename project…**. Renaming keeps the project open with its existing data.

**Find by ID.** Enter an exact document key and press Enter or **Search all collections**.
The app uses **Project catalog** paths and checks the key live through the data service on every
saved connection, including collections without indexes or sampled fields. It lists paths live
when a connection has no usable catalog, a bucket listing failed, or a cached lookup fails.
Enable **List collections live** to include newly added collections before the next catalog refresh.
Cancel keeps matches found so far.
Select a match to preview its JSON below the results. **Open document** opens it in **Documents**.

**Project catalog.** On the first visit to an unbuilt catalog, the tab offers to connect to the
project's saved connections. The progress card shows the completed connections, current bucket and
collection, and a **Cancel** button. Completed connections are saved if you cancel. Use **Refresh catalog**
to update the stored buckets, scopes, collections, and field names and types inferred from up to 500
documents per collection. If SQL++ reports a missing index, field discovery tries KV sampling
on Couchbase Server 7.6 or later. When neither method is available, the catalog checks the item
count and marks empty collections. Other affected collections keep their searchable paths and
any previously cached fields, with a sampling status in the tree. Browse the saved connections, buckets, scopes, collections, and
fields as a tree. Offline search expands matching paths so their parent nodes stay visible. Select
a result and choose **Open in Schema explorer** or press Enter to connect automatically and navigate
to its bucket, scope, or collection. Check **Catalog issues** for sources that could not be refreshed.

**Transfer projects.** Choose **Project → Export projects…**, check the projects to include,
then choose **Next…** and set a password for the single `.cbiproject` file. The current project
starts checked. The archive includes each selected project's saved connections and passwords,
queries and local JSON exports, including Deep load checkpoints. For **Project → Import projects…**,
enter the password, click **Next…**, and choose which projects to restore. All start checked.
Click **Import** to restore each selected project separately with a numeric suffix for names already in use.
Earlier single-project archives also work.

**Delete a project.** Select the project and choose **Project → Delete current project…**.
Confirm to permanently remove its local folder and saved credentials and return to the built-in
default workspace. The default workspace is protected even after renaming. Server data stays intact.

**Connecting.** The connection form is open on launch and folds itself away on a successful
connect — after that it is a screenful of details nobody reads again that session. The
*Connection* button in the title bar brings it back; a failed connect brings it back on its own,
with the diagnostics report underneath it.

**Choosing what to look at.** At the top of the Schema explorer tab, bucket, scope, collection
and discriminator sit on one row, in that order, because each one is only answerable once the one
before it is.

**Load (two steps).** *Load* counts every class over the whole collection on the server, range by
range (several at once), and downloads no document: the class list shows exact counts and %.
In the same pass it keeps up to 1,000 document keys per class, then fetches each class's sample
by key (no search) to list its fields with their sample presence, so selecting a class is instant.
Each class shows how far it has got: ○ counted, ◐ fields listed, ◑ partly analyzed, ● analyzed.
*Analyze all classes* ticks every field that never holds an object or an array, in every class,
and counts them all in one pass, after which Export holds the whole collection. Tick the fields to analyze (*Scalars* ticks all but objects and arrays; *All*,
*None*; ticks are by field name, so they carry across classes), then *Analyze selected*, or press
*Top 50* on one field's row: the server counts those fields in every class at once, over the whole
collection or its first N documents while the scan-limit switch is on, in one pass, and returns
only the counts — exact presence, the 50 most frequent values with
counts, distinct count, min and max. Analyzed fields get a ✓ and their numbers become exact. A
field with more than 1,000 distinct values in some range is marked approximate. On a server
without window functions the per-field totals are worked out in the app instead.

**Document keys.** The keys Load keeps per class give its key shapes (`acc::{uuid}`,
`otp::{n}`), shown when hovering a class and saved with a few example keys. The pane beside the
values lists documents of the selected class's sample (or a Deep load's oldest and newest) with
their JSON; *Copy key* and *Open in Query tab* (`SELECT … USE KEYS`) work on the one selected.
Each analyzed value comes with one document that holds it: select a value and press *Open
example*. Keys are shown and exported as they are, personal data included (e.g. `otp::<mobile>`).

**Deep load.** The other way: download the documents and summarise everything in the app. One read gathers everything. *Deep load* reads the collection's first N
documents by key while the **Scan limit** switch beside it is on, or the whole collection when it
is off (the switch is remembered between sessions; the number starts from Options; default on, 50,000)
in key-ordered pages of the Options batch size (gear in the title bar; default 1,000,000, kept in
`%APPDATA%\CouchbaseInsight\options.json`). Each page is cut into key ranges by keys-only queries on
the primary index, and the ranges are read at the same time (*Parallel reads* in Options, default
4), each as `META().id > after AND META().id <= end` with no sorting, so none is read twice or skipped. From those documents it
builds, per class (the discriminator, default `class`), the count and %, the first/last value of
the date field (guessed from the collection: `createdts`, `createdAt`, …), and per field its types,
seen, presence %, requirement, flags and values — all of them when there are 50 or fewer,
otherwise the 50 most frequent. Selecting a class or a field afterwards reads nothing. While it
runs, the window is dimmed under a card with progress (documents done of the total, batch N of M,
docs/s, time left) and **Cancel**, which keeps and shows what was read so far. After each page the
running summary is saved to `%APPDATA%\CouchbaseInsight\exports\`, so a load that is cancelled or
fails offers to resume next time. When it finishes, the caption checks the total against the
collection's count.

The same read also gathers, with no extra query (the page query only adds `META().expiration`
and `META().cas`): per class the documents with a TTL, the key shapes (`user::{uuid}`, `otp::{n}`),
the last write, and the oldest and newest document whole (not masked), plus which fields only one
of the two has; per field an example value, the "other" and "missing" counts beside its top
values, and the first and last date it was seen. Fields inside arrays are listed as
`items[].amount`. Hover a class for its TTL, key shapes and dates.

**Exact counts.** After a Load with a scan limit, *Count every class exactly* (under the class
list caption) counts every class over the whole collection on the server, one batch of keys at a
time, so only counts travel back. The list then shows the exact counts and %, and classes that
none of the documents read had appear with a count only. Export includes them.

**Gentle mode** (Options; default on). For running against the cluster the live application
uses: Load, Analyze and Deep load go one batch at a time with a 2-second pause between batches,
and each batch query runs with one fetch thread on the server, the server's default fetch sizes
and a 5-minute server-side timeout, so a stalled query is stopped instead of holding resources.
Off: several batches at once (*Parallel reads*) with large fetch groups, for the fastest read.
The batch size (default 100,000; 100K, 250K, 500K or 1M) sets how many keys each query covers.

**Collection summary.** Picking a collection shows its document count at once, read from the
collection's item count rather than by a scan.

**Export / Open export.** *Export…* saves what Load gathered as a JSON file; it reads nothing.
*Open export…* shows a saved file (or an unfinished load's checkpoint) in the explorer without a
connection; *Close file*, Load, or picking another collection goes back to the cluster.

**Schema explorer.** Classes on the left, filterable; the inferred schema on the right. Each field
shows its parent path dimmed in front of its own name, one badge per JSON type it was seen as, a
bar for how much of the sample contained it, and a flag when it collides with another field only by
case or was seen as more than one type. The headline numbers — fields, required, flagged, documents
read — are pills in the pane header. Clicking a field lists its most frequent values with counts.


## Workspace

Use the left rail to open Query, Schema, Documents, Project catalog or Find by ID.
Choose **+ Docs** or **+ Schema** for a fresh live tab. Selecting **Docs** or **Schema**
on an Explorer collection opens that collection in a new tab. The rail returns to the
last selected tab of each kind. Project catalog and Find by ID each reuse one tab.

Each Documents tab keeps its collection, page history, search key, selected document and
Table/JSON view. Use the collection dropdown to change the current tab. Each Schema tab
keeps its selection, filters, scan settings and analysis. Closing a live tab releases its
results. All tabs share the active project connection and write switch.
Reconnecting clears live data. On restart, live tabs reopen without connecting or
fetching data. Choose a collection after connecting.
The dock keeps Explorer above Saved queries or History. Drag the divider to resize them.
Select a collection for Query, Docs and Schema actions. In Documents, **Collections**
toggles the local browser. **Connection** opens the connection form over your workspace.

In Query, **Details** shows name, folder and tags. **Builder** shows query construction tools.
**Format** breaks top-level SQL++ clauses onto separate lines and supports Undo.
Use **Snapshot** in Documents or Schema, or **Open tab** for a result row, to keep
a read-only JSON copy while you navigate. Snapshots stay in memory and close on project switch or exit.

| Shortcut | Action |
| --- | --- |
| Ctrl+Shift+P | Search commands and open tabs. Use the arrow keys, Enter and Escape. |
| Ctrl+Shift+E | Toggle the database explorer from any section. |
| Ctrl+B | Collapse or reopen the Explorer and library dock. |
| Ctrl+T / Ctrl+W | Create a query tab / close the active tab. |
| Ctrl+Tab | Switch to the next open tab. |
| Ctrl+H | Open this project's searchable history. |
| Ctrl+S | Save the current query. |
| F2 | Rename an explicit AS alias and its references in the query editor. Enter confirms, Escape cancels and Ctrl+Z undoes the entire rename. |
| F5 / Ctrl+Enter | Run the current statement. |

**Explorer.** Live shows the active cluster's collections. Saved connections show their cached
catalog paths. Filter by name or by a path containing a slash. In Explorer, double-click a
collection or press Enter to prepare a limited SELECT in a new tab. Right-click a collection
in Explorer, Project catalog or Documents to browse it, inspect its schema or prepare a query.
Opening a cached path can connect to its saved profile. Browsing documents reads the first page.

**Tabs.** Each query keeps its own text, undo history, caret, builder, result and selected row.
Query, Documents and Schema tabs can run at the same time. Each tab runs one operation.
Use **Cancel** on the tab header, including a background tab. The **running** menu in the
status bar and the command palette also list cancellation actions for all running tabs. In a document draft, **Cancel request** stops the pending
create request. A cancelled write may already have reached the cluster. Verify the document
before retrying. Wait for operations to finish or cancel them before switching projects or
connections. Deep loads that use the same checkpoint file must run separately.

Switching tabs can select the saved profile that owns the query.
The connected cluster shown in the title bar remains the execution target.

**History.** Each project keeps the 30 most recent completed runs across restarts, including
failed and cancelled attempts. Press Ctrl+H to search SQL, variables, connection, date
or outcome. Clear history removes all entries in the current project, even when filtered.
The project’s history folder stores each run separately with Windows current-user data
protection. Statements, variable values and retained results can contain sensitive data.
Project archives exclude history.
Choose **Open** or double-click a history row to focus its matching tab, even after another run or a restart.
This keeps any newer result in the tab. If no tab matches the query and variables, the
first open restores a snapshot without executing the query. Both actions reuse that tab.
Snapshots are kept
for results up to 2,000 rows and 250,000 JSON characters. Larger results remain available
in their original tabs. **Run again** uses the same tab matching as Open and runs the query
there with the existing write checks. If the matching tab is already running, it only
focuses that tab. After reconnecting to the same
connection string, username and network mode, Run again can rerun the original statement
and variables. If the connection differs, choose Run on active, Open only or Cancel.
If the original destination cannot be verified after reconnecting, only Open is performed.

**Restoring the workspace.** On normal close or project switch, workspace.json in the project
directory records open tools, saved query IDs, active section and tab, caret offsets, pane sizes and view
preferences. Unsaved changes prompt for a decision. Discarded drafts reopen as blank tabs.
Results, history, credentials and write permissions are excluded. Startup does not reconnect.

## Query editor

**Variables.** Use named SQL++ parameters such as $phones in the statement. Open
**Variables** below the editor and choose **+ Add**. Enter the name `phones` without
the dollar sign and a single JSON value such as `["09000000001", "09000000002"]`.
Keep phone numbers quoted to preserve leading zeros. Select a variable by name to
edit its value independently. Use **JSON** to copy or edit the entire object. A query like SELECT RAW phone FROM $phones AS phone reads this array
without requiring a collection. Only referenced parameters are sent to the SDK.

Click a variable in the query to open its individual editor. Changing its name updates
all exact references in the active query, leaving strings, comments and quoted identifiers
alone. In the full JSON editor, rename one key at a time without changing its value.
Undo in the query editor reverts the rename and its references together.

Type `$` in the SQL++ editor to list variables from this tab. Continue typing to filter
the list. Choose a name with the arrow keys and press Enter or Tab, or click a name.
Escape dismisses the list. Suggestions stay hidden in comments, quoted strings and
backticked identifiers, and while the Variables JSON is empty or invalid.

**Extract** replaces the selected suggestion with a named parameter and adds its value
to the current tab. The suggestion list prioritizes literal arrays. Computed lists such
as [p.id, p.code] stay in the query. Edit the proposed name before extracting.
Undo reverses the extraction. Missing variables and invalid JSON stop execution.

Variable values travel with saved queries, exports, duplicates and project history.
Review them before sharing a query. Avoid storing secrets in variables.

Run and Save use the entire SQL++ statement in the active tab. **Builder** reveals two rows
that insert text at the caret.

- **The Query tab's own picker** (bucket › scope › collection, starting on the same default as the
  Schema explorer's after a connect, then independent). *Paste collection* inserts its
  `` `bucket`.`scope`.`collection` ``; picking a collection also lists its fields, from a sample of
  500 documents, for the condition row.
- **The condition row** (field, operator, value, *Add*). Type the value bare: *Add* quotes it from
  the field's sampled types, so a field only seen as a string gets `'09121234567'` rather than a
  number that never matches it; a value typed in quotes (`'x'` or `"x"`) is taken as that string,
  and `'` and `\` inside it are escaped. Nested fields come out as `` `address`.`city` ``. The
  condition goes in with `WHERE` when no WHERE comes before the caret, bare right after `WHERE`,
  `AND`, `OR`, `NOT` or `(`, and with `AND` after anything else.

*New* starts `SELECT META(c).id, c.* FROM <picked collection> AS c WHERE ` with the caret at the
end; left untouched it does not count as unsaved work. *Open in Query tab* (Schema explorer) puts a
by-key statement in the editor and points the Query picker at the same collection. The editor and
the JSON result pane are both syntax-highlighted. **Details** toggles the name, folder and tags.
**Actions** contains Duplicate, Save as new, import, export and deletion. **Table** shows the
fields across returned rows. Enable **Inspect** to see the selected row's JSON beside the table.
Results wider than 128 fields show the complete JSON in a single column. **JSON** shows the
entire result, including nested values. Switching views never reruns a statement. Ctrl+F in the
table opens JSON search. Copy always copies the complete JSON.

**Results → Export** saves all rows of the displayed result without rerunning the query.
Choose JSON for the complete array or CSV with headers for a nonempty result. CSV uses UTF-8,
includes fields in first-seen order and stores nested values as JSON in a cell. Import phone
numbers as text in spreadsheet apps to preserve leading zeros.

Every object and array
of a result that spans more than one line folds from the ▸/▾ marker in the margin; a new result
starts fully expanded, and *Expand all* / *Collapse all* in the result header do every fold at once. **F5** or **Ctrl+Enter** runs the query; a
running one can be cancelled. The pill over the result gives the server's own numbers: rows and
elapsed time for a read, documents changed for a write.

**Saved queries.** The pane on the left of the Query tab lists the queries saved for the connection
picked in the connection form, grouped by folder; the filter box matches name, folder, tag or
statement text. They can be browsed and edited without a connection; only running needs one.
Clicking a query opens it in the editor. The row above the editor names it: *Name*, *Folder*
(`fixes/otp`; `/` separates levels) and *Tags* (comma-separated). **Save** (Ctrl+S) writes the
query back under the same identity, so changing its name or folder and saving renames or moves it;
*Save as new* makes a copy, adding "(2)" when the name is taken. A `•` after the title marks unsaved
edits. Opening another query keeps the old tab available. Closing a dirty tab asks before discarding changes.
*Import…* adds the queries of an exported file to the current connection (a name already used in
its folder gets "(2)"); *Export…* saves the queries the list shows, all of them or those the filter
matches. Deleting a connection deletes its saved queries too, after offering to export them.

The queries live in `%APPDATA%\CouchbaseInsight\queries.json`, which holds no secrets. Every change
is written to a temporary file and swapped in, with the previous version kept as
`queries.json.bak`. A file that cannot be read is set aside as `queries.unreadable-<time>.json`
rather than overwritten; a file that is locked makes the list read-only for that session.

**Reads and writes.** A statement is a read only when its first keyword (comments and brackets
skipped) is `SELECT`, `WITH`, `EXPLAIN`, `ADVISE` or `INFER`; anything else — `UPDATE`, `DELETE`,
`INSERT`, `UPSERT`, `MERGE`, `CREATE INDEX`, `EXECUTE`, … — counts as a write, shows a red **WRITE**
badge beside Run, and gets a ✎ in the saved list. Reads are sent with the server's read-only flag,
so a write that got past the check is refused by the cluster itself. A write runs only while the
**Allow writes** switch is on — it is off at launch and turns itself off on every connect and
disconnect — and then only after a confirmation card that shows the whole statement and the cluster
it goes to. Enter does not confirm it; Escape cancels. Cancelling a write that is already running
only stops the wait in the app: the cluster may still have applied some or all of it.

**Theme.** Light and dark, switched from the title bar. The choice is remembered in
`%APPDATA%\CouchbaseInsight\ui.json`; before there is one, the app follows the Windows app theme.

## Setup

Credentials are never stored in the repository. Pick one of the two supported ways to supply them.

**User secrets (recommended).** Nothing lands in the working tree at all:

```bash
cd CouchbaseInsight
dotnet user-secrets set "Couchbase:ConnectionString" "couchbases://your-host"
dotnet user-secrets set "Couchbase:Username" "your-user"
dotnet user-secrets set "Couchbase:Password" "your-password"
```

**Local `appsettings.json`.** Copy the template and edit your copy:

```bash
cp CouchbaseInsight/appsettings.template.json CouchbaseInsight/appsettings.json
```

`CouchbaseInsight/appsettings.json` is gitignored, so your edits stay local. The file is optional —
the app starts fine without it.

Set `UseNetworkResolutionExternal` to `true` when connecting through a public IP or SSH tunnel, and
`false` when you are on the same network as the nodes. The flag is passed to the SDK in both
directions — `NetworkResolution.External` or `NetworkResolution.Default`, never `Auto`.

That matters on any cluster where a node publishes an `external` alternate address. Under `Auto` the
SDK may decide to address the *whole* cluster by those alternates, so a LAN connection to reachable
internal IPs quietly retargets a public IP it cannot open a key-value socket to. Bootstrap still
reports success, the SDK ends up holding no nodes, and every call afterwards fails with
`Service mgmt is either not configured or cannot be reached` — an error that names the service it
happened to ask for first and says nothing about the real cause. The app now rejects that state at
connect time and says so in the diagnostics pane instead.

## Where credentials live

Either source above is only a *first-run seed*. On startup the app migrates it into a saved
connection profile, after which:

- **Passwords** go to Windows Credential Manager under `CouchbaseInsight:` for Default or
  `CouchbaseInsightProject:<project-id>:` for other projects.
- **Connection metadata** goes to `connections.json` in the workspace folder. Default uses
  `%APPDATA%\CouchbaseInsight`, and each new project uses its own folder under `projects` there.

Neither location is inside the repository. Deleting a profile in the app also removes its vault
entry.

## Build

```bash
dotnet build
```

Requires the .NET 10 SDK on Windows (WPF).
