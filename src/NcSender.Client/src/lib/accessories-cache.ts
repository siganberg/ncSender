// The accessory list as it was last read, kept while the app runs.
//
// Reading the list asks each device, so it is not instant. Accessories opens
// with this copy: the menu is there at once, and the page shows that it is
// reading until the fresh answer replaces it.
export const accessoriesCache: { list: any[] } = { list: [] };

let asked = false;
/** Read the list once in the background, so even the first open has its menu. */
export function prefetchAccessories(baseUrl: string) {
  if (asked) return;
  asked = true;
  setTimeout(async () => {
    try {
      const res = await fetch(`${baseUrl}/api/accessories`);
      if (res.ok && !accessoriesCache.list.length) accessoriesCache.list = await res.json();
    } catch {
      asked = false;
    }
  }, 3000);
}
