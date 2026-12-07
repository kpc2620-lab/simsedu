# Run SIMS in GitHub Codespaces

1. On the repository page, click **Code → Codespaces → Create codespace on main**.
2. Wait 3–5 minutes the first time. The codespace installs .NET 10, starts SQL Server, builds SIMS,
   creates the database with sample data and demo accounts, and starts the web on port **7100**.
3. Open the **Ports** tab, find **SIMS web (7100)** and open the link that ends with `-7100.app.github.dev`.
   The port is set to **Public**, so you can send this link to other people.

## Demo accounts

| Role | Username | Password |
|---|---|---|
| Admin | `admin` | `Admin@123456` |
| Lecturer | `GV001` or `GV002` | `Teacher@123456` |
| Student | `SV2024001` (and the other sample students) | `Student@123456` |

These accounts and all data are samples that live only inside the codespace.

## Good to know

- The web runs only while the codespace is running. A codespace stops after about 30 minutes without use;
  open it again from **Code → Codespaces** and SIMS starts by itself.
- E-mail is turned off here. Google sign-in works after you add two **Codespaces secrets**
  (GitHub → Settings → Secrets and variables → Codespaces): `GOOGLE_CLIENT_ID` and `GOOGLE_CLIENT_SECRET`,
  and add `https://<codespace-name>-7100.app.github.dev/signin-google` to the Authorized redirect URIs in Google Cloud.
  A Google account can sign in only when its e-mail belongs to a SIMS account.
- If the page does not open, run `bash .devcontainer/start.sh` in the terminal and read `tail -f /tmp/sims.log`.
