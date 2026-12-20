const emptyTexts = {
  favorite: 'You have no favorites yet. Open a book to add it.',
  'to-read': 'You have no books that you want to read yet. Open a book to add it.',
  like: 'You have not liked any books yet.',
  dislike: 'You have not disliked any books yet.'
};

async function showList() {
  const params = new URLSearchParams(location.search);
  const type = params.get('type') in emptyTexts ? params.get('type') : 'favorite';
  const pageSize = params.get('pageSize') ?? $('page-size').value;
  $('page-size').value = pageSize;
  $('page-size').onchange = () => location.href = `?${new URLSearchParams({ type, pageSize: $('page-size').value })}`;
  for (const link of $('lists').children) {
    if (link.search === `?type=${type}`) link.ariaCurrent = 'page';
    link.search += `&pageSize=${encodeURIComponent(pageSize)}`;
  }

  const address = page => `?${new URLSearchParams({ type, pageSize, page })}`;
  const { results, page, totalPages, totalResults } = await api(`/api/me/books/${type}${address(params.get('page') ?? 1)}`);
  // Removing a book can make the last page disappear.
  if (totalPages && page > totalPages) return location.replace(address(totalPages));

  $('status').textContent = totalResults === 0 ? emptyTexts[type] : totalResults === 1 ? '1 book.' : `${totalResults} books.`;
  $('results').replaceChildren(...bookCards(results));
  showPager(page, totalPages, page => location.href = address(page));
}

showList().catch(error => {
  $('status').textContent = error.message;
  $('status').classList.add('text-red-700');
});

// Browsers can also bring back the whole page as it was before you changed a book.
addEventListener('pageshow', event => {
  if (event.persisted) location.reload();
});
