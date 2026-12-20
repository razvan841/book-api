# book-api

Search for books, keep lists of them, and get recommendations based on your taste.

**Stack:** ASP.NET Core (.NET 10), PostgreSQL, Redis, plain JavaScript with Tailwind.
Book data comes from [Open Library](https://openlibrary.org/).

## Run it

Docker is required

**On Windows**, double-click `start.cmd`. It gets the latest version of the `main` branch, starts everything, and then shows a
link that works on every device on the same network, such as a phone on the same Wi-Fi. The first time, it also creates `.env`
with random secrets.

The update needs Git. Without Git or internet, on another branch, or when it would overwrite your own changes, `start.cmd` says so
and starts the version you already have.

**By hand**, or on another system:

1. Copy `.env.example` to `.env` and fill it in:
   - `POSTGRES_PASSWORD`
   - `Jwt__SigningKey`: at least 32 characters. Use `openssl rand -base64 48` to generate a secure one.
   - `OpenLibrary__Contact`: optional, your email address. Open Library needs no account or key, but it allows 3 requests
     per second instead of 1 when it knows how to contact you. The address is sent along with every request to Open Library.
2. Run `docker compose up --build`. The first build also downloads the model that encodes text (23 MB).
3. Open http://localhost:8081 and log in with the demo account below, or register.

The tables and a demo account are created on startup. On the very first start, the log shows one failed
query on `__EFMigrationsHistory`. That is expected: it is how Entity Framework finds out the database is empty.

**Demo account:** username `demo`, password `Demo-books1`.

### Run the tests

This needs the .NET 10 SDK, and Docker for a temporary PostgreSQL.

```
dotnet test
```

## API

| Endpoint | Login needed | What it does |
|---|---|---|
| `POST /api/auth/register` | No | Creates an account and returns a token |
| `POST /api/auth/login` | No | Returns a token |
| `GET /api/me` | Yes | Returns the logged-in user |
| `GET /api/books/search` | Yes | Finds books, in pages |
| `GET /api/books/{id}` | Yes | Returns the details of one `book`, and your own `interactions` with it. The ID is the number in Open Library's own ID: 45804 for `OL45804W` |
| `PUT /api/books/{id}/{type}` | Yes | Adds an interaction with a book. The type is `like`, `dislike`, `to-read` or `favorite`. Returns all your interactions with that book |
| `DELETE /api/books/{id}/{type}` | Yes | Removes an interaction, and returns the ones that are left |
| `GET /api/me/books/{type}` | Yes | Lists your books of one type, for example `/api/me/books/to-read?page=2`. The last one added comes first. It takes the same `page` and `pageSize` as a search |
| `GET /api/genres` | Yes | Lists the genres to filter on |
| `GET /api/languages` | Yes | Lists the original languages to filter on |
| `GET /health` | No | Reports whether PostgreSQL and Redis are reachable |

Register and login take `{"userName": "...", "password": "..."}`. A password needs at least 6
characters.
Send the token with other requests as `Authorization: Bearer <token>`.

### Search parameters

All of them can be combined, for example `/api/books/search?genre=science-fiction&yearFrom=1960&yearTo=1979&minRating=4`.
None is required by itself, but a search needs at least one parameter other than `includeAdult`, `sort`, `limit`, `page` and
`pageSize`.

| Parameter | Meaning |
|---|---|
| `title` | Words in the title, or in the title of one of its editions |
| `author` | Name of the author |
| `authorId` | ID of the author, used instead of the name |
| `genre` | ID of a genre from `/api/genres`. Repeat it to find books that have all of them |
| `originalLanguage` | ID of a language from `/api/languages`, such as `rum` for Romanian |
| `yearFrom`, `yearTo` | Year of first publication, from 1000 to the current year |
| `minRating` | Average rating, from 0 to 5 stars |
| `minVotes` | Number of reviews |
| `includeAdult` | `true` also shows adult books. They are left out by default |
| `sort` | `recommended`, `rating`, `votes`, `newest` or `oldest` |
| `limit` | How many books to find, at most 1,000. The default is 100 |
| `page` | Which page to return, starting at 1 |
| `pageSize` | Books per page, from 1 to 100. The default is 20 |

When several authors fit the name, there are no results yet. Instead, `authorChoices` lists those authors, with their ID,
name, number of books and best-known book. Search again with the ID of the one you mean, as `authorId`.

### Errors

Every error is JSON in the same format, [ProblemDetails](https://www.rfc-editor.org/rfc/rfc9457). The text is in `detail`,
or in `errors` when specific fields are wrong.

| Status | When |
|---|---|
| 400 | A field has a wrong value, for example "Year from must be a whole number." |
| 401 | Not logged in, the token has expired, or the username or password is wrong |
| 404 | The book or address does not exist |
| 409 | The username is already taken |
| 415 | The request is not JSON |
| 429 | Too many requests. The `Retry-After` header says how many seconds to wait |
| 500 | Something unexpected went wrong on our side |
| 503 | Open Library does not respond, is too busy, or the search is too broad for it |

## Open Library

The app uses two endpoints of `https://openlibrary.org`:

| Open Library endpoint | Used for |
|---|---|
| `GET /search.json` | Everything about books: searches, the book page, your own lists, and the books that recommendations are based on. One request returns up to 100 complete books, with their description, subjects and rating. |
| `GET /search/authors.json` | Finds the authors behind a name, with their number of books and readers. |

A search is one query in the language of [Solr](https://openlibrary.org/search/howto). This one is for science fiction from the sixties:

```
readinglog_count:[1 TO *]
  AND first_publish_year:[1960 TO 1969]
  AND subject_key:("science_fiction" OR "science-fiction" OR "american_science_fiction" OR "fiction_science_fiction_general")
  AND NOT subject_key:("fiction_erotica" OR "fiction_romance_erotica" OR "fiction_romance_erotic" OR "erotic_stories" OR "bdsm" OR "smut")
```

### What to know about the data

Volunteers fill in Open Library, so it is less tidy than a commercial source.

- **Genres** do not exist, only subjects that people type in. The app maps the common spellings of 28 genres
  (see [Genres.cs](src/BookApi/Books/Genres.cs)). Of the 1,000 most-read books, about 1 in 7 has none of them.
- **The original language** is not stored, only the languages of all editions. So the app looks at two other things
  (see [Languages.cs](src/BookApi/Books/Languages.cs)):
  - The Library of Congress number. Libraries number literature by original language, so a translated Dostoevsky still has a
    Russian number.
  - Many books have no such number. Those count as Romanian, for example, when they have a Romanian edition and none in English,
    French, German, Spanish or Italian.

  English is everything with an English edition, except literature with a number of another language. This is an estimate:
  translated nonfiction such as *Sapiens* counts as English, and a translation that has its own page on Open Library can count
  as the language it was translated into.
- **Single editions** without a page for the book itself also show up in searches. The app leaves them out, so the total of a
  search can be a bit too high until all of its books are loaded.
- **Adult books** have no mark. The app leaves out books with subjects such as "erotic stories" and "smut". That catches
  *Fifty Shades of Grey*, but not every book: some have no such subject. Only the API can include them, not the page.
- **Reviews** are star ratings from 1 to 5. Even popular books have few: half of the 1,000 most-read ones have fewer than 60.
- **Titles** are in the original language. For titles with letters outside the English alphabet, such as 三体, the app shows
  the title of an English edition when there is one. *Die Verwandlung* stays as it is.

## Recommendations

"Recommended for you" sorts the search results. Every book gets one score:

```
score = w × taste + (1 - w) × reviews        w = feedback / (feedback + 5), at most 0.8
```

`feedback` is the number of books a user liked, disliked, saved or favorited. Without feedback only the reviews count,
with 5 books both parts count equally, and from 20 books on taste counts for 80%. The reviews always keep the other 20%.

**Taste** is content-based: it compares what books are about. The title and description count for 60%, and the genres for 40%.

The title and description go through a sentence encoder as one text. The encoder is
[all-MiniLM-L6-v2](https://huggingface.co/sentence-transformers/all-MiniLM-L6-v2), a small model from the BERT family with an
Apache 2.0 license. It reads about the first 200 words. The title comes first, so a long description cannot push it out.
The model is made for English, so it says less about descriptions in other languages.

Each of the 28 genres adds one more number: whether the book has that genre or not.

The user's taste is the sum of the books they gave feedback on: a favorite counts for 1, a like for 0.6, "want to read"
for 0.3 and a dislike for -0.5. The cosine similarity between that sum and a book is its taste score.

**Reviews** is the rating, corrected for the number of reviews. It goes from 0 for one star to 1 for five stars:

```
reviews = ((number of reviews × rating + 20 × 3.7) / (number of reviews + 20) - 1) / 4
```

A book with a 5 from 2 reviews counts as a 3.8, while a 4.5 from 500 reviews stays a 4.5. The 3.7 is a bit below the usual 4.1
on Open Library, so an unknown book does not beat a decent one.

## Decisions

| Decision | Why |
|---|---|
| Open Library as the book API | It is free, needs no key, and one search call returns title, author, year, description, subjects and rating. |
| One API project and one test project | The app is small. More layers would add files without making it easier to follow. |
| Redis is optional at runtime, PostgreSQL is not | Redis only holds cached data, so losing it should make the app slower, not break it. `/health` reports `Degraded` without Redis and `Unhealthy` without PostgreSQL. |
| Without Redis, the app continues at once | It asks Open Library directly instead of waiting for Redis to come back. If Redis is reachable but hangs, each call gives up after a quarter of a second, instead of the default 5 seconds. |
| Open Library's answers are cached for an hour | It asks apps to do so. Sorting, going to another page and repeating a search need no new requests, and a higher limit only loads the extra books. All users share the cache. |
| The cache has two layers | .NET's `HybridCache` keeps answers in the app's memory, which is fastest, and in Redis, which survives a restart of the app. When several users search for the same thing at once, only one request goes to Open Library. |
| The app limits its own requests | Open Library allows 1 request per second, or 3 with a contact address, and may block apps that send more. Requests wait for their turn, and when too many are waiting, the user is asked to try again. |
| Requests are retried twice | Short problems go unnoticed. An attempt may take 12 seconds, because Open Library itself gives up after 10. A request with its retries may take 30. |
| No books after 10 seconds counts as a failure | When Open Library gives up, it sometimes says that there are no books. Otherwise the app would show that, and keep it in the cache for an hour. |
| 20 book requests per minute per user | That is enough for normal browsing, and it stops a script from using up the requests that Open Library allows us. |
| Books are always requested 100 at a time | That is the default limit of a search, and usually takes 1 to 4 seconds. Open Library can return 1,000 at once, but needed more than 6 seconds for 500. |
| Open Library applies all filters, except the minimum rating | It cannot filter on the average rating: such a search finds nothing or fails. The app filters the books it gets, and loads more until there are enough. It stops after 1,000 books, and the page says so. |
| Without a title or author, only books that someone has on a list | Open Library needs 10 seconds to go through its millions of other books, and often gives up. |
| A search without a title shows the most-read books first | Open Library has no other order that gives well-known books. With a title, the best match comes first. |
| Text from users never becomes part of the query language | Symbols such as `*` and `:` are removed, and AND, OR and NOT become lowercase. |
| The page asks who you mean | "Tolkien" fits J.R.R. and his son Christopher. Someone with exactly the full name you typed comes first, then the author with the most readers. |
| Authors with less than 1% of the readers of the best match are left out | Open Library has many duplicates of well-known authors. "Stephen King" finds five, and one of them has nearly all the readers. You can still reach the others through their books. |
| Secrets come from `.env` | Git ignores that file, so they are never committed. The app refuses to start if one it needs is missing. |
| PostgreSQL and Redis only listen on `127.0.0.1` | You can open them with a database viewer on your own machine, but they are not reachable from the network. |
| Ports 8081, 5433 and 6380 | One higher than the usual ones, so this app can run next to dept-movie-api. |
| A small `Users` table instead of ASP.NET Core Identity | Identity adds four tables, mostly for features this app does not have. Only its password hasher is used, because hashing is easy to get wrong. |
| Usernames are stored in lowercase | `Demo` and `demo` are the same account, without needing a second, normalized column. |
| Interactions only store the user, the book ID, the type and the time | Open Library stays the source of all book data, so nothing in our own database gets outdated. The cost: when Open Library removes a book or merges it with another one, it disappears from your lists. |
| A dislike replaces a like and a favorite, and the other way around | Opposite opinions about the same book make no sense, and would confuse the recommendations. "Want to read" is separate: it says what you want to read, not what you think of it. |
| `PUT` and `DELETE` instead of one request that switches | Sending the same request twice, for example after a bad connection, gives the same result. |
| Adding an interaction locks the user's row | Requests of one user that arrive at the same time are handled one by one. Otherwise a like and a dislike could both be stored. |
| Recommendations are calculated on demand | Only the interactions are stored, so a new like counts immediately. The books with feedback take one extra request per 100. The 384 numbers of a book are cached for an hour, like Open Library's answers. |
| Cosine similarity, without training a model | It needs no data from other users and works from the first like. The cost is that nobody can say what each of the 384 numbers means. |
| The sentence encoder runs inside the app | ONNX Runtime runs the model in C#, on the processor. There is no Python service, extra container or paid API to set up. |
| The build downloads the model | That keeps a large file out of Git. The version is fixed and checked with a hash. |
| One-hour tokens, no refresh tokens | Less code and nothing extra to store. The cost is logging in again after an hour, and a token cannot be revoked before it expires. |
| Tokens have no start time | Docker's clock on Windows can jump back a few seconds. A new token would then be "not valid yet", and you would land on the login page again. |
| Endpoints need a login by default | Forgetting a setting on a new endpoint leaves it locked instead of open. A test lists the public ones. |
| Rate limit on login and register | 10 requests per minute per IP address slows down password guessing. There is no lockout per account, which keeps the user data minimal. Docker Desktop hides the addresses of other devices, so everyone on your network shares these 10. |
| A new search cancels the previous one | Otherwise it would keep using up the requests per second after you look for something else. |
| Several genres means all of them | Every extra filter narrows the search, so genres do too. |
| Sorting reorders the books that are shown | It works the same for every kind of search, and recommendations need the books first anyway. |
| The page address contains the search | The back button, a reload and a shared link all show the same results. |
| The API serves the web page, from `src/BookApi/frontend` | One address for both means no CORS setup. |
| Browsers check for new page files on every visit | Without this, a browser can combine a new page with an old script after an update, and the page breaks. Unchanged files are not downloaded again. |
| Tailwind comes from a CDN | It needs no build step. The version is fixed and checked with a hash. The cost is that the page needs internet access for its styling. |
| The browser keeps the token in `localStorage` | You stay logged in when you open a book in a new tab. Scripts on the page can read it, so book texts are only ever added as plain text, never as HTML. |
| Tests use a fake Open Library | They run without internet access to it, and can imitate missing data on purpose. |
| The demo password is in the repository | It lets you try the app straight away. Everyone on your network can use that account and change its lists, so register your own to keep yours. |
| A script shows the link for other devices | A container cannot see the network address of the laptop it runs on, so Docker Compose cannot print it. |
| No HTTPS | The app is meant for a network you trust, such as at home. Passwords are sent unencrypted, so do not use it on public Wi-Fi. |
