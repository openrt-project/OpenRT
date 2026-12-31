# Map server

What the game asks a map server and how it reads the answers.

In code: `OpenRT/MapDownloads/MapServerRequests.cs`, `InterfaceVersion`

**What every request names.** `OpenRT-Api-Version: <version>`, the version of this page that the game was written for,
and `User-Agent: OpenRT/<version of the game>`. After a sign-in, `Authorization: Bearer <token>` joins them. The `v1` in
the paths stays as it is. A file is fetched from the address that the server gave for it, which can be anywhere: that
request carries neither the version of the interface nor the token.

| Request | Answer that the game takes |
| :--- | :--- |
| `GET api/v1/maps` with the search in the query | 200, one page of maps |
| `GET api/v1/maps/counts` | 200, how many maps each mode and each game has |
| `GET api/v1/maps/{map}` | 200, one map |
| `GET api/v1/maps/{map}/versions/{version}/files` | 200, the files of a version, with their addresses |
| `GET api/v1/files/{sha256}` | a redirect (3xx) to where the picture or the music lies for a short time |
| `POST api/v1/game/sessions` with `name`, `password` and `device` | 201, the token and the account's name |
| `GET api/v1/me` | 200, the account's name, its state and the downloads of the day |
| `DELETE api/v1/session` | 204, this session is over |
| `DELETE api/v1/me/sessions` | 204, every session of the account is over |

**A refusal** has a status from 400 up and can have a problem document (RFC 9457) as its body. The game reads the member
`code` of that document. A code it does not know changes nothing: the status then says what happened.

**A game that is too old.** A server that no longer takes an older version answers with status 400 and the code
`ERR_API_VERSION_TOO_OLD`. The game then says that it needs an update and where to get it. It keeps the sign-in and the
downloads, and everything that needs no server goes on. `ERR_API_VERSION_TOO_OLD` is only for a date older than all
those the server takes. Any other version the server does not take (a newer date, a date between taken versions, a
non-date such as `draft` when it is not taken, or conflicting header values) is refused with status 400 and
`ERR_API_VERSION_UNKNOWN`, which the game treats as an ordinary refusal by status rather than asking for an update.
`DELETE api/v1/session` and `DELETE api/v1/me/sessions` are accepted regardless of `OpenRT-Api-Version`, so an old game
can still end sessions. A server that does not look at the header answers as always.

**When the date moves.** Only a change that a game in use cannot read gets a new date: a member that goes away, gets
another name, another type or another meaning, and a new member that a request must have. A server takes a new version
before a game sends it.

**What an older game does with something new.** These additions need no new date, because every version of the game reads
them like this:

| What is new | What the game does |
| :--- | :--- |
| A member of an answer | Ignores it. |
| A state of the account | Keeps the player signed in and shows the state as unknown. A server that wants a session over ends it with a refusal. |
| A game or a mode of a map | Shows the name as the server writes it. A map of a game it cannot put together says that it needs a newer version. |
| A code of a refusal | Goes by the status. |
| A kind of entry or message in a list of several kinds | Leaves out that entry and reads the others. No list has kinds today; one that gets them follows this rule. |

## 2026-12-31

- Changed: every request to the server names this version, and a server can answer that the game is too old for it.
- Why: the `v1` in the paths did not say what changed, so that a change on one side could break the other without a clear message.
- Features: none
- Old data: nothing is stored. Games from before this version send no `OpenRT-Api-Version`.
- Examples: OpenRT.Tests/Fixtures/Versions/map-server/2026-12-31/
- Change: #272
