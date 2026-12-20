const $ = id => document.getElementById(id);

async function api(path, { method = 'GET', body, signal } = {}) {
  const headers = {};
  const token = localStorage.getItem('token');
  if (token) headers.Authorization = `Bearer ${token}`;
  if (body) headers['Content-Type'] = 'application/json';

  let response;
  try {
    // Without no-store, the back button can show an old answer, such as a book you just removed from a list.
    response = await fetch(path, { method, headers, body: body && JSON.stringify(body), cache: 'no-store', signal });
  } catch {
    throw new Error('We cannot reach the server. Please check your connection and try again.');
  }

  const data = await response.json().catch(() => null);
  if (response.ok) return data;

  // No token, or an expired one: go to the login form, and come back here afterwards.
  if (response.status === 401 && !path.startsWith('/api/auth/')) {
    localStorage.removeItem('token');
    sessionStorage.setItem('returnTo', location.href);
    location.replace('/');
    return new Promise(() => {});
  }

  const validationErrors = Object.values(data?.errors ?? {}).flat().join(' ');
  throw new Error(validationErrors || data?.detail || data?.title || 'Something went wrong. Please try again in a moment.');
}

// Book texts come from outside, so they are only ever added as text, never as HTML.
function element(tag, className, ...content) {
  const node = document.createElement(tag);
  node.className = className;
  node.append(...content);
  return node;
}

function cover(book, className) {
  if (!book.coverUrl)
    return element('div', `${className} flex items-center justify-center bg-slate-200 text-sm text-slate-600`, 'No cover');

  const image = element('img', `${className} object-cover`);
  image.src = book.coverUrl;
  image.alt = '';
  image.loading = 'lazy';
  return image;
}

function rating(book) {
  return book.voteCount ? `★ ${book.rating.toFixed(1)} (${book.voteCount.toLocaleString('en')} reviews)` : 'No reviews yet';
}

function bookCards(books) {
  return books.map(book => {
    const card = element('a', 'flex gap-4 rounded-lg border border-slate-200 bg-white p-3 hover:border-sky-700',
      cover(book, 'h-36 w-24 shrink-0 rounded'),
      element('div', 'min-w-0 flex-1',
        element('h2', 'font-semibold', `${book.title} (${book.year ?? 'year unknown'})`),
        element('p', '', book.authors.map(author => author.name).join(', ')),
        element('p', 'text-sm text-slate-600', [rating(book), ...book.genres].join(' · ')),
        element('p', 'mt-1 line-clamp-3', book.description || 'No description available.')));
    card.href = `book.html?id=${book.id}`;
    return element('li', '', card);
  });
}

function showPager(page, totalPages, goToPage) {
  $('pager').hidden = totalPages < 2;
  $('page').textContent = `Page ${page} of ${totalPages}`;
  $('previous').disabled = page <= 1;
  $('next').disabled = page >= totalPages;
  $('previous').onclick = () => goToPage(page - 1);
  $('next').onclick = () => goToPage(page + 1);
}
