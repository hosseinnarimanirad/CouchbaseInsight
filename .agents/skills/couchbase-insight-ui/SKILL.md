---
name: couchbase-insight-ui
description: Design, prototype, implement or review CouchbaseInsight desktop UI and UX in WPF, including Query, Documents, Schema explorer, connection dialogs, theme changes and keyboard workflows. Use for interface work in this repository.
---

# CouchbaseInsight UI

Start with the requested journey and its failure mode. Inspect the relevant bindings in CouchbaseInsight/MainWindow.xaml or Views/ and the corresponding ViewModel. Check README.md for existing behavior. Treat docs/query-preview.html as an offline design concept with synthetic data. Its table mode and layout are proposals.

## Review a flow

Apply ux-audit to screenshots when an audit is requested. Trace one task from entry to feedback and recovery. Record the screen, visible evidence, user impact, severity (0 cosmetic through 4 blocking) and a testable correction. Separate assumptions about keyboard or runtime behavior from observations. Use synthetic data for previews and exclude credentials, connection strings and real documents from captures.

## Design for a database operator

Adapt wpf-ui-style to the existing shell. Keep project, active cluster, collection path and write state legible together. Use a compact left navigator, flexible editor and resizable results for Query. Give Run query visual priority. Keep Save and Cancel easy to find. Accommodate long collection names with trimming plus a way to read or copy the full path.

- Start with 4/8/16 DIP spacing, 28–32 DIP controls, 26–32 DIP grid rows and aligned numeric columns. Let text and DPI determine minimum heights. Use monospace for code and keys.
- Show selected, hover, keyboard focus, disabled and error states in both themes. Pair status colors with words. Keep selection distinct from hover when focus moves to the editor.
- Distinguish no connection, loading, cancelled, zero rows and failure. Identify stale results after edits or failed execution. Keep the query intact for recovery.
- Preserve Allow writes, confirmation and document key/location checks. Keep query and document write permissions scoped to their existing flows.

## Implement with WPF

Follow wpf guidance for bindings and threading. Reuse CommunityToolkit.Mvvm commands, existing view boundaries and AvalonEdit integration in Views/Editors.cs. Keep I/O asynchronous and UI-bound changes on the dispatcher. Preserve row virtualization and avoid nested scrolling around large grids.

Use Themes/Controls.xaml for shared styles and DynamicResource for swappable brushes. Add matching keys to Themes/Dark.xaml and Light.xaml. Preserve the first merged dictionary in App.xaml for ThemeManager. Check editor highlighting after a live switch.

## Verify the affected behavior

For application changes build CouchbaseInsight.sln. When available use winapp-ui-automation on a local test instance. Identify its window with `winapp ui list-windows -a CouchbaseInsight`, target its handle, inspect accessible names and values, then release with `winapp ui yield`. Use an offline fixture or authorized test cluster. Avoid writes during visual validation.

For Query check Ctrl+S, F5/Ctrl+Enter on a safe sample, cancellation, Escape for pending writes and Ctrl+F in results. For Documents verify the selected key matches JSON after paging. Check keyboard focus, narrow windows, long names and 100%/150% scaling in both themes as relevant. Report what actually ran and any unverified states.
