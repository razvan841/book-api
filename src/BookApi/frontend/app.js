const form = $('search-form');
let currentSearch = new AbortController();

form.elements.yearFrom.max = form.elements.yearTo.max = new Date().getFullYear();

async function start() {
  if (!localStorage.getItem('token')) {
    if (sessionStorage.getItem('returnTo')) $('login-error').textContent = 'Please log in to continue.';
    $('login').hidden = false;
    return;
  }

  const [genres, languages] = await Promise.all([api('/api/genres'), api('/api/languages')]);
  $('languages').append(...languages.map(({ id, name }) => new Option(name, id)));
  $('genres').append(...genres.map(genre => {
    const checkbox = element('input', 'accent-sky-700');
    checkbox.type = 'checkbox';
    checkbox.name = 'genre';
    checkbox.value = genre.id;
    return element('label', 'flex cursor-pointer items-center gap-2 rounded px-2 py-1 hover:bg-slate-100 has-checked:bg-sky-100', checkbox, genre.name);
  }));
  $('search').hidden = $('account').hidden = false;
  form.elements.title.focus();
  await search();
}

function showGenreNames() {
  const names = [...$('genres').querySelectorAll(':checked')].map(checkbox => checkbox.parentElement.textContent);
  $('genre-names').textContent = names.join(', ') || 'Any';
}

// The address of the page holds the whole search, so the back button, a reload and a shared link all work.
async function search() {
  const params = new URLSearchParams(location.search);
  form.reset();
  for (const field of form.elements) {
    const values = params.getAll(field.name);
    if (field.type === 'checkbox') field.checked = values.includes(field.value);
    else if (values.length || field.type === 'hidden') field.value = values[0] ?? '';
  }
  showGenreNames();

  currentSearch.abort();
  currentSearch = new AbortController();
  const { signal } = currentSearch;
  $('results').replaceChildren();
  $('pager').hidden = true;
  $('status').textContent = '';
  $('status').classList.remove('text-red-700');
  if (!location.search) return;

  $('status').textContent = 'Searching...';
  const slow = setTimeout(() => $('status').textContent = 'Searching... This can take half a minute the first time.', 3000);
  try {
    showResults(await api(`/api/books/search?${params}`, { signal }), Number(form.elements.limit.value));
  } catch (error) {
    if (signal.aborted) return;
    $('status').textContent = error.message;
    $('status').classList.add('text-red-700');
  } finally {
    clearTimeout(slow);
  }
}

function go(params) {
  history.pushState(null, '', `?${params}`);
  search();
}

function goToPage(page) {
  const params = new URLSearchParams(location.search);
  params.set('page', page);
  go(params);
}

// Several authors have the name. Picking one repeats the search with their ID.
function showAuthors(authors) {
  $('status').textContent = 'Which author do you mean? Pick one, or type more of the name.';
  $('results').replaceChildren(...authors.map(({ id, name, bookCount, knownFor }) => {
    const params = new URLSearchParams(location.search);
    params.set('author', name);
    params.set('authorId', id);
    const card = element('a', 'block rounded-lg border border-slate-200 bg-white p-3 hover:border-sky-700',
      element('h2', 'font-semibold', name),
      element('p', 'text-sm text-slate-600', [knownFor && `Known for ${knownFor}`, bookCount === 1 ? '1 book' : `${bookCount.toLocaleString('en')} books`].filter(Boolean).join(' · ')));
    card.href = `/?${params}`;
    return element('li', '', card);
  }));
}

function showResults({ results, page, totalPages, totalResults, totalMatches, author, authorChoices }, limit) {
  if (authorChoices.length) return showAuthors(authorChoices);

  const count = totalResults === 0 ? 'No books found' : totalResults === 1 ? '1 book' : `${totalResults} books`;
  $('status').textContent = [
    author && `Author: ${author}.`,
    totalMatches === null && totalResults < limit
      ? `${count} with this rating among the first 1,000. Add another filter to find more.`
      : totalMatches === null || totalMatches > limit
        ? `The first ${totalResults}${totalMatches ? ` of ${totalMatches.toLocaleString('en')}` : ''} books.`
        : `${count}.`
  ].filter(Boolean).join(' ');

  $('results').replaceChildren(...bookCards(results));
  showPager(page, totalPages, goToPage);
}

// Logging in and registering share one form.
$('switch').addEventListener('click', () => {
  const register = $('log-in').value === 'login';
  $('login-title').textContent = $('log-in').textContent = register ? 'Register' : 'Log in';
  $('log-in').value = register ? 'register' : 'login';
  $('password').autocomplete = register ? 'new-password' : 'current-password';
  $('password-rules').hidden = !register;
  $('switch-question').textContent = register ? 'Already have an account?' : 'No account?';
  $('switch').textContent = register ? 'Log in here' : 'Register here';
  $('login-error').textContent = '';
});

$('show-password').addEventListener('click', () => {
  const show = $('password').type === 'password';
  $('password').type = show ? 'text' : 'password';
  $('show-password').textContent = show ? 'Hide' : 'Show';
  $('show-password').ariaLabel = show ? 'Hide password' : 'Show password';
});

$('login').addEventListener('submit', async event => {
  event.preventDefault();
  $('login-error').textContent = '';
  try {
    const { accessToken } = await api(`/api/auth/${event.submitter.value}`, {
      method: 'POST',
      body: Object.fromEntries(new FormData(event.target))
    });
    localStorage.setItem('token', accessToken);
    const returnTo = sessionStorage.getItem('returnTo');
    sessionStorage.removeItem('returnTo');
    location.replace(returnTo ?? location.href);
  } catch (error) {
    $('login-error').textContent = error.message;
  }
});

form.addEventListener('submit', event => {
  event.preventDefault();
  go(new URLSearchParams([...new FormData(form)].filter(([, value]) => value)));
});

// Without a search in the address, search() only clears the form and the results.
$('reset-filters').addEventListener('click', () => {
  if (location.search) history.pushState(null, '', '/');
  search();
});

// Another name is another author, so the ID of the previous one no longer fits.
form.elements.author.addEventListener('input', () => form.elements.authorId.value = '');

$('genres').addEventListener('change', showGenreNames);

// The genre list closes like a normal dropdown.
addEventListener('click', event => {
  if (!$('genre-picker').contains(event.target)) $('genre-picker').open = false;
});
addEventListener('keydown', event => {
  if (event.key === 'Escape') $('genre-picker').open = false;
});

for (const id of ['sort', 'page-size'])
  $(id).addEventListener('change', () => {
    if (location.search) form.requestSubmit();
  });

$('log-out').addEventListener('click', () => {
  localStorage.removeItem('token');
  location.href = '/';
});

addEventListener('popstate', search);

start().catch(error => $('message').textContent = error.message);
