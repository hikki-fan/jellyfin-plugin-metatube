# Actor identity safety

JavDB movie credits and actor-name search can return different actor IDs for
the same display name. Censored and uncensored entries can also have separate
IDs. A unique name-search result is not sufficient evidence to assign an ID.

The plugin retains an explicitly configured actor provider ID and loads that
exact actor. Manual actor identification remains available through search.
It does not automatically replace a Gfriends or other actor ID with a JavDB ID
based only on the name.

When no actor ID is available, automatic name lookup accepts a unique exact-name
non-JavDB fallback, preferring Gfriends. Gfriends avatars remain supported.
An ambiguous lookup or a JavDB-only name result leaves the automatic identity
unassigned; it does not select the first result.

The current public MetaTube movie response carries actor names, not the original
JavDB actor links. Assigning JavDB actor IDs automatically requires independent
movie-credit evidence. Existing libraries can be repaired by validating each
Person's complete movie credits and updating only the Person provider ID.
Different confirmed JavDB IDs must remain separate, even when names match.

Do not consolidate actors by reposting whole movie metadata without checking
every cast member: Emby can resolve all cast names again and merge unrelated
same-name records. Never use a raw SQLite write to repair actor associations.
