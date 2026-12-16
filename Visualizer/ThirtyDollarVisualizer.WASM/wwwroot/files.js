import { browserStorage, download, save, walk } from './workspace.js';

const start = document.getElementById('start');
const message = document.getElementById('message');
const section = document.getElementById('files');
const list = document.getElementById('file-list');
const add = document.getElementById('add-files');
const picker = document.getElementById('file-picker');
const all = document.getElementById('download-all');

/**
 * Lists the files in the browser's storage on the start page, to move them to and from the device.
 * @param zip Takes the files' paths and their contents as { bytes } objects, and returns a ZIP's bytes.
 */
export async function showFiles(zip) {
    const storage = await browserStorage();
    let files = [];

    async function refresh() {
        files = [];
        for await (const [path, handle, parent] of walk(storage))
            if (handle.kind === 'file') files.push({ path, handle, parent });
        files.sort((first, second) => first.path.localeCompare(second.path));
        list.replaceChildren(...files.map(row));
        list.hidden = all.hidden = files.length === 0;
    }

    // The Visualizer lists the storage once, when it starts, so it can't start halfway through a change.
    async function run(action) {
        start.disabled = section.inert = true;
        message.textContent = '';
        try {
            await action();
        } catch (error) {
            message.textContent = String(error);
        }
        await refresh().catch(error => { message.textContent = String(error); });
        start.disabled = section.inert = false;
    }

    function row(file) {
        const item = document.createElement('li');
        const name = document.createElement('span');
        name.textContent = file.path;
        item.append(name,
            button('Download', file, async () => download(file.handle.name, await file.handle.getFile())),
            button('Delete', file, async () => {
                if (confirm(`Delete “${file.path}” from this browser?`)) await file.parent.removeEntry(file.handle.name);
            }));
        return item;
    }

    function button(label, file, action) {
        const element = document.createElement('button');
        element.type = 'button';
        element.textContent = label;
        element.setAttribute('aria-label', `${label} ${file.path}`);
        element.addEventListener('click', async () => {
            await run(action);
            // The list was rebuilt, and the button that had the focus went with it.
            add.focus({ preventScroll: true });
        });
        return element;
    }

    add.addEventListener('click', () => picker.click());
    picker.addEventListener('change', async () => {
        const chosen = [...picker.files];
        // Lets the same file be chosen again.
        picker.value = '';
        await run(async () => {
            for (const file of chosen) {
                const taken = files.some(existing => existing.path === file.name);
                if (taken && !confirm(`Replace “${file.name}” in this browser?`)) continue;
                await save(await storage.getFileHandle(file.name, { create: true }), file);
            }
        });
    });
    all.addEventListener('click', () => run(async () => {
        // ponytail: every file is in memory at once; stream the ZIP if libraries outgrow that.
        const contents = [];
        for (const { handle } of files)
            contents.push({ bytes: new Uint8Array(await (await handle.getFile()).arrayBuffer()) });
        download('Thirty Dollar Visualizer.zip', new Blob([zip(files.map(file => file.path), contents)]));
    }));

    await refresh();
    section.hidden = false;
}
