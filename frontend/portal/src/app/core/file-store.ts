// Files kept in the browser: the wizard draft across the Keycloak redirect and, in the simulator, the
// uploaded documents. IndexedDB stores File objects as they are; without IndexedDB (unit tests) a Map is used.

const DB = 'ais10-portal';
const STORE = 'files';

let opening: Promise<IDBDatabase> | null = null;
const memory = new Map<string, File>();

const db = (): Promise<IDBDatabase> =>
  (opening ??= new Promise((resolve, reject) => {
    const request = indexedDB.open(DB, 1);
    request.onupgradeneeded = () => request.result.createObjectStore(STORE);
    request.onsuccess = () => resolve(request.result);
    request.onerror = () => reject(request.error);
  }));

const run = async <T>(mode: IDBTransactionMode, op: (s: IDBObjectStore) => IDBRequest<T>): Promise<T> => {
  const store = (await db()).transaction(STORE, mode).objectStore(STORE);
  return new Promise((resolve, reject) => {
    const request = op(store);
    request.onsuccess = () => resolve(request.result);
    request.onerror = () => reject(request.error);
  });
};

const hasIdb = (): boolean => typeof indexedDB !== 'undefined';

export const fileStore = {
  async get(key: string): Promise<File | undefined> {
    if (!hasIdb()) return memory.get(key);
    return (await run('readonly', (s) => s.get(key))) as File | undefined;
  },
  async set(key: string, file: File): Promise<void> {
    if (!hasIdb()) {
      memory.set(key, file);
      return;
    }
    await run('readwrite', (s) => s.put(file, key));
  },
  async delete(key: string): Promise<void> {
    if (!hasIdb()) {
      memory.delete(key);
      return;
    }
    await run('readwrite', (s) => s.delete(key));
  },
  /** Deletes all keys that start with the prefix. */
  async deletePrefix(prefix: string): Promise<void> {
    if (!hasIdb()) {
      [...memory.keys()].filter((k) => k.startsWith(prefix)).forEach((k) => memory.delete(k));
      return;
    }
    await run('readwrite', (s) => s.delete(IDBKeyRange.bound(prefix, prefix + '￿')));
  },
};

export const uuid = (): string =>
  typeof crypto !== 'undefined' && 'randomUUID' in crypto
    ? crypto.randomUUID()
    : 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, (c) => {
        const r = (Math.random() * 16) | 0;
        return (c === 'x' ? r : (r & 0x3) | 0x8).toString(16);
      });

/** Saves a file through a temporary link (download-document, download-offer, download-policy). */
export const saveFile = (file: File): void => {
  const url = URL.createObjectURL(file);
  const a = document.createElement('a');
  a.href = url;
  a.download = file.name;
  a.click();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
};
