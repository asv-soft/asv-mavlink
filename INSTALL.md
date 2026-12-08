# ASV agent skills in asv-mavlink

Use the [upstream installation procedure](https://github.com/asv-soft/agent-skills/blob/cdfa323fb3cfa62e29b91934091de3fed427f3a0/agents/INSTALL.md) for source selection, permissions, runtime discovery, validation, and installation records. This project uses its native installation route with the following layout.

- The root [AGENTS.md](AGENTS.md) retains project instructions outside the ASV markers. The block between them contains the upstream rules and their exact source revision. Omit the upstream file-level front matter when embedding its body.
- Each upstream skill is installed under [.agents/skills](.agents/skills/) as an ordinary directory. Project and third-party skills may share this parent. This installation guide belongs to the project.

## Update an existing installation

1. Read the previous revision from the managed block. Compare its upstream tree with the installed block and previously installed skill files. Obtain the requested new revision of the same source. For a plain-folder source, use a saved base snapshot and content manifest.
2. Derive ownership from the previous source tree and installation record. Preserve all content outside the markers byte-for-byte, including nested instruction files, other runtimes' entrypoints, and local additions within skill directories. On first installation, append one marked block and treat pre-existing skills as unowned. Inspect both directory and declared skill names for collisions.
3. Prepare the merged result before writing. Update unchanged managed content from upstream. For local edits, compare base, installed, and incoming versions and preserve independent edits. Resolve overlapping changes, missing or ambiguous markers, and unowned name collisions with the maintainer before replacing anything. Remove retired files only when owned and unchanged. Keep the previous installation available until validation succeeds.
4. Verify one marker pair, unchanged project content, resolved links, expected skill names and file contents, and a second installation producing no diff. Update the source pin and upstream procedure link together with the validated content. Verify discovery in a fresh session if required by the client.
