// D215: Intercom's real reply box is TipTap (on ProseMirror), not the bare ProseMirror stand-in of D113. The probe on the
// user's Intercom (2026-12-04) saw: class "tiptap ProseMirror", ARIA role textbox, one paragraph per line, lines ending in
// a no-break space, and the app's reader unable to find the caret ("CaretUnknown") once the reply had several lines.
// URL options, so one test run can tell which of these matters:
//   ?role=0   no role="textbox" / aria-multiline on the editable
import { Editor } from '@tiptap/core';
import StarterKit from '@tiptap/starter-kit';
import { TextSelection } from '@tiptap/pm/state';

const q = new URLSearchParams(location.search);
const role = q.get('role') !== '0';

const editor = new Editor({
  element: document.getElementById('ed'),
  // D218: no markdown shortcuts: a typed "- " or "1. " at a line start became a list item and the page itself swallowed the
  // marker (stress run 97: "4 words instead of 5"). Intercom's box keeps what was typed.
  extensions: [StarterKit.configure({ bulletList: false, orderedList: false, listItem: false, heading: false, blockquote: false, codeBlock: false, horizontalRule: false })],
  content: '<p></p>',
  editorProps: { attributes: role ? { role: 'textbox', 'aria-multiline': 'true', 'aria-label': 'Reply' } : {} },
  autofocus: 'end',
});
window.editor = editor;

// The box's text, one line per paragraph (TipTap's own reading, not the DOM).
window.getText = () => editor.state.doc.textBetween(0, editor.state.doc.content.size, '\n', '￼');

// Lines as paragraphs ("" = an empty paragraph); a line may end in a no-break space, as Intercom's did.
window.setLines = lines => {
  editor.commands.setContent(lines.map(l => ({ type: 'paragraph', content: l ? [{ type: 'text', text: l }] : [] })));
  return true;
};

// The caret at the end (or start) of line n (0-based; -1 = the last), with focus in the box.
window.caretAt = (n, where) => {
  const doc = editor.state.doc;
  const k = n < 0 ? doc.childCount + n : n;
  let pos = 0;
  for (let i = 0; i < k; i++) pos += doc.child(i).nodeSize;
  pos += where === 'start' ? 1 : doc.child(k).nodeSize - 1;
  editor.view.dispatch(editor.state.tr.setSelection(TextSelection.create(doc, pos)));
  editor.view.focus();
  return true;
};

// The selection as Chromium reported Intercom's caret (D215): from the end of line n to the start of line n+1, holding
// only the paragraph break.
window.edgeSelection = n => {
  const doc = editor.state.doc;
  let pos = 0;
  for (let i = 0; i < n; i++) pos += doc.child(i).nodeSize;
  const end = pos + doc.child(n).nodeSize - 1;
  editor.view.dispatch(editor.state.tr.setSelection(TextSelection.create(doc, end, end + 2)));
  editor.view.focus();
  return true;
};
