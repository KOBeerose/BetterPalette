---
title: Windows
order: 4
summary: The Windows version shares the Rust core and the Mac's keys with Ctrl for ⌘. It's written and compiled, but it has never run on a PC.
---

# Windows

> **Warning:** The Windows shell has only been compiled, on a Mac. It has never run on Windows. Treat everything on this page as untested.

## What it is

A WPF app on .NET 8 over the same Rust core as the Mac app, with no NuGet packages. It covers:

- apps (Start Menu, App Paths and Store apps), Windows Settings pages, bangs, quicklinks and emoji;
- the calculator, units, currency, colours, time zones and date maths, as answer cards;
- system commands and encrypted clipboard history;
- Calculator History, past searches, pins, favourites, Search Fonts, Caffeinate, Quit All, Auto Quit, image conversion, OCR and Ask AI basics (Ollama, OpenAI-compatible, Anthropic).

QR codes and Apple Intelligence aren't part of it. Raycast extensions are a first milestone: installed with `windows\install-extension.ps1`, run sandboxed in an AppContainer, without the Store, sign-in, AI or menu-bar commands yet (see [Raycast Extensions](../extensions/extensions.md)).

## Keys

The Mac's keys, with Ctrl in place of ⌘:

| Keys | What it does |
|---|---|
| [[Ctrl+Space]] | The palette. Press it again on an empty search for the clipboard |
| [[Ctrl+Alt+V]] | Clipboard History |
| [[Ctrl+K]] | All actions |
| [[Ctrl+1–9]] | Run a visible row |
| [[Ctrl+,]] | Settings |

One difference: in Clipboard History, delete is [[Ctrl+D]], because [[Ctrl+X]] stays Cut.

## Building and testing it

On the PC, from the repo:

```powershell
.\windows\build.ps1 -Bangs $HOME\Coding\bang\public -Install
```

Prerequisites, what's implemented, where data lives and the step-by-step **PC test checklist** are in [`windows/README.md`](../../../windows/README.md#pc-test-checklist) in the repo. Run that checklist before relying on it.
