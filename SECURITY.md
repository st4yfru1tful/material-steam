# Security Policy

Material Steam is a local desktop front end that reads Steam configuration and library metadata, opens supported Steam protocol links, and caches application-owned data. It must never become an authentication proxy, credential collector, DRM bypass, process injector, or replacement for Steam's protected services.

## Supported versions

Security fixes are applied to the latest published release and the current development branch. Older releases may be asked to upgrade before a fix is provided.

## Report a vulnerability

Please do not open a public issue for a suspected vulnerability. Use the repository's **Security** tab and choose **Report a vulnerability** to submit a private GitHub security advisory.

Include:

- the affected version or commit;
- a concise description and realistic impact;
- reproducible steps using sanitized data;
- relevant logs with usernames, Steam IDs, paths, tokens, and other personal data removed;
- a suggested mitigation, if known.

Do not send real Steam passwords, Steam Guard codes, API keys, session cookies, private keys, or full `userdata` contents. Do not test a report against accounts, machines, or services you do not own or have explicit permission to assess.

## Security boundaries

Material Steam should:

- treat registry values, Valve KeyValues data, artwork, URLs, and filesystem paths as untrusted input;
- validate and normalize paths before reading, launching, or opening folders;
- use supported `steam://` links or official HTTPS pages for protected actions;
- keep all normal operation at standard-user privilege;
- redact secrets and personal identifiers from logs;
- verify TLS and avoid executing downloaded content;
- store no Steam password or Steam Guard secret.

Issues that require bypassing Steam authentication, DRM, VAC, purchase controls, or another party's account are outside this project's scope and will not be implemented.
