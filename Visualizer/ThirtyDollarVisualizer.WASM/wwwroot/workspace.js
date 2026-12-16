/** Whether the user picks a folder of theirs. Without a picker, the files live in the browser's storage. */
export const picksFolder = 'showDirectoryPicker' in window;

export async function browserStorage() {
    // Private windows can refuse the storage, and Safari before 26 can't write to it from a page.
    const storage = window.FileSystemFileHandle?.prototype.createWritable &&
        await navigator.storage.getDirectory().catch(console.warn);
    if (!storage) throw new Error('This browser has nowhere to keep your files. ' +
        'Private windows and older browsers do not allow it.');
    // Every page on this host shares the storage, so the files get a folder of their own.
    return storage.getDirectoryHandle('visualizer-workspace', { create: true });
}

/** Everything in a folder as [path, handle, parent folder]. A folder comes before what it holds. */
export async function* walk(directory, prefix = '') {
    for await (const [name, handle] of directory.entries()) {
        const path = prefix + name;
        yield [path, handle, directory];
        if (handle.kind === 'directory') yield* walk(handle, `${path}/`);
    }
}

export async function save(handle, data) {
    const stream = await handle.createWritable();
    try {
        await stream.write(data);
        await stream.close();
    } catch (error) {
        try { await stream.abort(); } catch { }
        throw error;
    }
}

export function download(name, blob) {
    const link = document.createElement('a');
    link.href = URL.createObjectURL(blob);
    link.download = name;
    link.click();
    // The browser reads the blob after the click returns, so the URL has to outlive it.
    setTimeout(() => URL.revokeObjectURL(link.href), 60_000);
}

export async function chooseWorkspace() {
    const root = picksFolder
        ? await window.showDirectoryPicker({ mode: 'readwrite' })
        : await browserStorage();
    // Asks the browser to keep the files when the disk runs low. They are stored whatever it answers.
    if (!picksFolder) navigator.storage.persist().catch(console.warn);
    const entries = [];
    for await (const [path, handle] of walk(root))
        entries.push({ Path: path, IsDirectory: handle.kind === 'directory' });

    async function file(path, create) {
        const parts = path.split('/');
        if (parts.some(part => !part || part === '.' || part === '..' || part.includes('\\')))
            throw new Error('Invalid workspace path.');
        const name = parts.pop();
        let parent = root;
        for (const directory of parts) parent = await parent.getDirectoryHandle(directory);
        return parent.getFileHandle(name, { create });
    }

    return {
        entries,
        async read(path) {
            const handle = await file(path, false);
            return { bytes: new Uint8Array(await (await handle.getFile()).arrayBuffer()) };
        },
        async write(path, bytes) {
            await save(await file(path, true), bytes);
            // An export is meant for use elsewhere, so the device gets a copy. A project is saved over
            // and over, so it is only downloaded from the start page.
            if (!picksFolder && !path.toLowerCase().endsWith('.tdwproj'))
                download(path.split('/').pop(), new Blob([bytes]));
        }
    };
}
