# Engineer Square website licensing

Customers download the same installer, open it, and register their contact details and computer. Registration appears as Pending at https://www.engineersquare.in/admin/activations. From that entry, the administrator issues a five-digit activation code, creates a renewal code/file, or revokes the computer.

Register and activate online once. Licences are signed, product-specific, and tied to the installation and computer. Revocation is checked at startup and every 15 minutes while online; an offline app retains its signed expiry. Business data is retained. The customer's local owner account is separate from the website admin account.

Build: Windows: ./scripts/package-windows.ps1 (no manifest). Mac: bash scripts/package-macos.sh --no-launch.

Never package a private signing key, customer database, admin password, or server credential. The verification public key is intentionally included. Initial builds are test installers without Windows publisher verification or Apple notarization. Mac downloads currently target Apple silicon.

The website protocol and owner guide are maintained in the ES-website repository: https://github.com/Vijaysoni9097/ES-website/blob/main/docs/universal-desktop-licensing.md
