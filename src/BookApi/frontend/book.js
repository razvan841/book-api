function authorLinks(authors) {
  const links = authors.flatMap(({ id, name }, index) => {
    const link = element('a', 'text-sky-700 underline', name);
    link.href = `/?${new URLSearchParams({ author: name, authorId: id })}`;
    return index ? [', ', link] : [link];
  });
  return element('p', '', 'By ', ...links);
}

const interactions = { like: 'Like', dislike: 'Dislike', 'to-read': 'Want to read', favorite: 'Favorite' };

function interactionButtons(book, current) {
  const message = element('p', 'text-red-700');
  message.role = 'alert';
  let busy = false;

  const buttons = Object.entries(interactions).map(([type, label]) => {
    const button = element('button', 'cursor-pointer rounded border border-sky-700 px-3 py-1 text-sky-700 aria-pressed:bg-sky-700 aria-pressed:text-white', label);
    button.value = type;
    button.addEventListener('click', async () => {
      if (busy) return;
      busy = true;
      message.textContent = '';
      try {
        const method = button.ariaPressed === 'true' ? 'DELETE' : 'PUT';
        show(await api(`/api/books/${book.id}/${type}`, { method }));
      } catch (error) {
        message.textContent = error.message;
      }
      busy = false;
    });
    return button;
  });

  // One click can change several buttons: a dislike also removes a like.
  const show = chosen => buttons.forEach(button => button.ariaPressed = chosen.includes(button.value));
  show(current);
  return element('div', '', element('div', 'flex flex-wrap gap-2', ...buttons), message);
}

async function showBook() {
  const id = new URLSearchParams(location.search).get('id') ?? '';
  const { book, interactions } = await api(`/api/books/${encodeURIComponent(id)}`);
  document.title = book.title;

  const facts = [book.year && `First published in ${book.year}`, book.pages && `${book.pages} pages`, rating(book)].filter(Boolean);
  const source = element('a', 'text-sky-700 underline', 'View on Open Library');
  source.href = `https://openlibrary.org/works/OL${book.id}W`;

  const text = element('div', 'flex min-w-0 flex-1 flex-col gap-3', element('h1', 'text-3xl font-bold', book.title));
  if (book.subtitle) text.append(element('p', 'text-lg text-slate-600', book.subtitle));
  if (book.authors.length) text.append(authorLinks(book.authors));
  text.append(
    element('p', 'text-slate-600', facts.join(' · ')),
    element('p', 'text-slate-600', book.genres.join(', ')),
    interactionButtons(book, interactions),
    element('p', 'whitespace-pre-line', book.description || 'No description available.'),
    element('p', '', source));

  const large = { ...book, coverUrl: book.coverUrl?.replace('-M.jpg', '-L.jpg') };
  $('book').replaceChildren(cover(large, 'h-96 w-64 shrink-0 rounded'), text);
}

$('back').hidden = history.length < 2;
$('back').addEventListener('click', () => history.back());

showBook().catch(error => $('book').replaceChildren(element('p', 'text-red-700', error.message)));

// Browsers can bring back the whole page as it was, with buttons that have changed since.
addEventListener('pageshow', event => {
  if (event.persisted) location.reload();
});
