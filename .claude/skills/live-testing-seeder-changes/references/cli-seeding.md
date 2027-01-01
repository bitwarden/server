# CLI seeding: JSON output, credential checks and long series

Three things the step 2 recipe in `SKILL.md` does not cover. Each section says when it applies.

## `--output json`

With `--output json`, stdout is one credentials document in place of the result rows. It holds every master password hash and decrypted user key, the decrypted organization key, the decrypted provider key and client organization keys, the organization `clientSecret` and every access token, and the step 2 grep does not reliably mask them. Send stdout to a file under `$RUN` as step 2 does, print it only through this filter, which leaves out all of them, and delete the file when the checks are done. When a regression.md row asserts something about a secret field, use a `jq` expression that prints only a count or whether the field is set, never the value, such as `jq '([.users[] | select(.userKeyB64 == null)] | length), (.organizationKeyB64 != null)'`.

```bash
RUN="${TMPDIR:-/tmp}/<run-dir>"; mkdir -p "$RUN"; chmod 700 "$RUN"
jq 'del(.users[].masterPasswordHash, .users[].userKeyB64, .organizationKeyB64, .organizationApi.clientSecret, .accessTokens[].token, .provider.providerKeyB64, .provider.clients[]?.organizationKeyB64)' "$RUN/seed-<id>.out"
jq '.accessTokens | length' "$RUN/seed-<id>.out"   # the count only, never the tokens
```

These two lines replace the two stdout `grep` lines of step 2. The stderr read and the `rm` stay the same.

`preset --list --output json` holds no secrets: `preset --list --output json 2>/dev/null | jq -r '.organization[], .individual[], .provider[]'` lists the preset names.

## Token requests (regression.md's `SeedCredentials` row)

The row asks for a password grant and a `client_credentials` grant. Both go to the Identity token endpoint, `POST http://localhost:33656/connect/token`. Read the secret from the JSON file into a shell variable with `jq -r` and pass it to `curl --data-urlencode` in the same command, without echoing it. The response body holds an access token, so discard it and print only the HTTP status. Run these before the step 2 `rm`.

```bash
RUN="${TMPDIR:-/tmp}/<run-dir>"; mkdir -p "$RUN"; chmod 700 "$RUN"
h=$(jq -r --arg e <email> 'first(.users[] | select(.email == $e)).masterPasswordHash' "$RUN/seed-<id>.out") \
  && curl -s -o /dev/null -w '%{http_code}\n' http://localhost:33656/connect/token \
       --data-urlencode "grant_type=password" --data-urlencode "client_id=web" --data-urlencode "scope=api offline_access" \
       --data-urlencode "username=<email>" --data-urlencode "password=$h" \
       <the device fields and the header the row names>
```

For the `client_credentials` grant, read `.organizationApi.clientSecret` the same way and send it as `client_secret`, with `client_id` set to `.organizationApi.clientId` and `scope=api.organization`.

## `bws` check (regression.md's `CreateMachineAccountsStep` row)

The check needs the Secrets Manager CLI. Before seeding, run `command -v bws >/dev/null || echo 'bws not installed'`. If it is missing, tell the developer, run the other checks, and report the `bws` check as unverified.

Seed with `--output json` and run this before the `rm`. It prints only the secret count. `bws` calls the Bitwarden cloud unless the config points it at the local stack. `<vault>` is the vault host from step 1.3. `bws` refuses `http://` URLs, so if that host is not HTTPS, report the check as unverified. A machine account can have several tokens, so `first` picks one. An account with no access prints `0`. If no count prints, check the machine account name and that `<vault>/api/alive` and `<vault>/identity/alive` answer before calling it a failure. If either does not, report the check as unverified.

```bash
RUN="${TMPDIR:-/tmp}/<run-dir>"; mkdir -p "$RUN"; chmod 700 "$RUN"
bws -f "$RUN/bws.toml" config server-api <vault>/api \
  && bws -f "$RUN/bws.toml" config server-identity <vault>/identity \
  && bws -f "$RUN/bws.toml" config state-dir "$RUN/bws-state" \
  && t=$(jq -r --arg m <machine-account> 'first(.accessTokens[] | select(.machineAccount == $m)).token' "$RUN/seed-<id>.out") \
  && BWS_ACCESS_TOKEN="$t" bws -f "$RUN/bws.toml" secret list -o json | jq length
```

## A long series of seeds

Write a sequential loop of the step 2 seed commands, each with its own `seed-<id>` output files, to `$RUN/seed.sh`, start `bash` on it in the background, and wait for its notification. Leave the reads and the `rm` out of the loop and run them per seed afterwards, because later checks can need the files. Define this guard at the top of `seed.sh` and call `seed` instead of `dotnet run`; it refuses any seed without `--mangle`, for `organization`, `individual` and `provider` runs as well as `preset`. Set `NOBUILD=1` to add `--no-build` (step 4.2).

```bash
seed() { case " $* " in *" --mangle "*) ;; *) echo "REFUSED: no --mangle: $*" >&2; return 2;; esac
         dotnet run --project util/SeederUtility ${NOBUILD:+--no-build} -- "$@"; }
```

Then match the running loop with `pgrep -f "[s]eed.sh"` (the brackets keep the pattern from matching the shell running `pgrep`), confirm from its output that the child seed finished, and to stop early kill only the loop shell.
