# Writing comments and docs

This guide covers comments in code and build files, doc comments, and Markdown. The reader has the code in front of them, but none of the context you had while writing. They may read it months later, when the task and its discussion are long gone.

## What a comment is for

A comment tells the reader what they need to use the code or to change it safely, and can't quickly see in the code itself. That is usually one of these:

- **What the thing is**, when its name and type don't say. A doc comment's summary, a format, a unit and the meaning of a result all count.
- **A constraint or a risk**, such as a browser quirk, or an ordering that other code relies on. The test is whether someone tidying the code would break something without the comment.

Leave out:

- what the code already says plainly;
- a list of the code's branches, when one sentence of intent would do;
- history and debate: what was tried, replaced or decided against, and why one design beats another;
- anything tied to the work in progress, such as the request or prompt, the failure that revealed a problem, or an issue number;
- measurements that go stale, such as timings, file sizes and the span count of a sample trace;
- a defence of a convention that [AGENTS.md](../AGENTS.md) already sets;
- praise and asides, such as "worth knowing" or "earns its place".

If the code needs no comment, write none. One reason is enough: state it once, and don't argue the case.

A doc comment is for someone calling the member. A note for someone changing its body goes inside the body, next to the line it protects.

## What a doc is for

A Markdown doc covers what no single file can show, such as how the parts fit together, a rule that applies everywhere, or how to run something. Don't retell the code in a doc, because the two drift apart. Put a fact about one file or setting beside the code or in the project file, and let the doc point there.

## How to write a sentence

- **Lead with what the thing is or does.** Conditions and details come after the main statement. A comment above a block of code starts with what the block is for.
- **One fact per sentence.** Give each case its own sentence, or use a list.
- **Name the thing.** "It", "this", "that", "those" and "in that case" make the reader work out what you mean.
- **Keep "that" and "which" in long phrases.** "The calls the host holds" reads fine, but "the spans the rows the view shows hold" makes the reader hunt for where the subject ends.
- **Don't chain facts with commas or dashes.** A clause such as ", which …" or ", with …" usually wants to be a sentence of its own.
- **Give the reason beside the claim**, with "because", "so" or "otherwise".
- **Start similar sentences the same way.** Varied wording makes the reader look for a difference that isn't there.
- **Use the project's terms, not private idioms.** "Self time", "clock group" and "active span" are NekoTrace terms, explained where they are defined. "Pays for it" and "answering a different question" are idioms that only make sense to their author.
- **Prefer plain words to colloquial ones**: "recalculates all of them", not "redoes the lot".
- **Avoid "at once".** It means both "immediately" and "at the same time".
- **Say what each result means.** Say when a method returns false, null or -1, and what throws. Leave it out when the member follows a convention that the reader already knows, such as a `Try` method that returns false on failure.
- **Longer is fine when it reads easily.** Several short sentences beat one packed sentence of fewer words.

## Line breaks

In code comments, start each sentence on a new line. When a sentence is too long for one line, break it at a clause, not at the last word that fits.

In Markdown, put each paragraph, list item and table row on one line, however long it runs.

## Examples

The "before" comments come from NekoTrace. Some examples are shortened or reworded.

A condition that hides what the thing is:

- Before: "Narrower than this the shading can't be made out, and most spans of a big trace are, zoomed out."
- After: "The narrowest span whose self time is shaded, because narrower shading can't be made out."

Pronouns with no name to anchor them:

- Before: "After a pointercancel the pointer can be gone, and releasing one that is throws."
- After: "Releasing capture throws if the pointer no longer exists. After a pointercancel, the pointer can be gone."

A summary that describes a detail instead of the member:

- Before: "Raised on hover as well as on click - it drives what the detail panel is showing."
- After: "Sets the callback for changes to the active span. The active span is the span that the detail panel shows. It changes on hover as well as on click."

An idiom in place of the reason:

- Before: "Solved on demand, so a trace nobody adjusts never pays for it."
- After: "The offsets are solved only when first needed, so a trace whose clock skew is never adjusted skips that work."

A risk, stated so that nobody tidies the code into a bug:

- Before: "Never writes the CSS size, or it loops."
- After: "This never sets the CSS size, because that would trigger a resize callback, and the callback calls this again."

A measurement that will go stale:

- Before: "Well past anything local, but bounded: ingesting the 230,313 span trace out of a file takes real time, and a caller staring at a stalled pipe should eventually be told rather than left."
- After: "Long enough to upload a very large trace, but still finite, so a stalled server is reported in the end."

A design decision argued in a doc comment:

- Before: "Three independent switches rather than one `minimal|standard|full` level. A level bundles unrelated decisions, so a caller who wants one of them has to accept the rest."
- After: nothing. The summary already says "How much of each span to render", and the properties show the switches.

## The writing pass

Work ends with a writing pass, much as it ends with a test run. Once no more changes are expected, review every comment, doc comment and doc that the work added or changed. Do it once, at the very end, so that it covers the final text. If the pass changes code files, build again. Review commit messages and pull request text the same way when you write them.

An AI agent should ideally give the pass to a sub-agent that starts without the conversation. The agent that did the work already knows what each comment means, so it misses what a new reader would stumble on. Give the sub-agent this guide and the list of changed files or the diff. Don't explain the work, because the explanation would fill the gaps that the pass is there to find. The sub-agent reports any comment that it can't work out, and the agent that did the work answers or fixes it. Without sub-agents, do the pass yourself.

1. **Read the code first.** Read the code that the comment describes, and enough around it to know what it does and why.
2. **Work out what the comment means.** If you can't, trace the code until you can. If you still can't tell, leave the comment and ask its author. Don't rewrite from a guess.
3. **Decide to keep, rewrite or delete.** Delete a comment that fails the tests in [What a comment is for](#what-a-comment-is-for). Keep one that already follows this guide, even if more could be said.
4. **Rewrite from the code, not from the old comment.** Editing the old sentences into shape brings their phrasing along. Afterwards, check that each fact worth keeping survived.
5. **Make related writing match.** Update other writing that says the same thing, such as other overloads, the CLI and MCP descriptions, or docs.
6. **Reread as a stranger.** Read each sentence once, as someone who knows the code but not your work. If a sentence needs a second read, rewrite it.

In your summary, say that you did a writing pass, and list any reasons you added so that the author can confirm them.

### Checklist

- Does the first sentence say what the thing is or does?
- Could any "it", "this", "that" or "those" mean more than one thing?
- Is any sentence longer than about 20 words, or does it have more than one comma? Try splitting it.
- Does the comment retell the code's branches instead of giving the intent?
- Does it mention the task, a failure you chased, an option you rejected, or a number that will go stale?
- If it gives a reason, would someone break something without knowing it?
- Does it say what each result and each failure means?
