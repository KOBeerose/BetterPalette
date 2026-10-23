// C ABI of the Rust core (core/src/lib.rs). Link target/release/libbp_core.a.
#include <stdint.h>

typedef struct Core Core;

// Result kinds, the first field of each lc_query record:
//   0 app, 1 setting, 2 bang, 3 url, 4 calculator, 5 web search, 6 unit/currency conversion,
//   7 an option inside a settings pane (keywords matched by whole words, ranked below panes and commands).
// Records are separated by \x1e, fields (kind, title, subtitle, action) by \x1f.
// Calculator and conversion actions are "copy:<text>".

Core *lc_new(void);
void lc_add_item(Core *core, uint8_t kind, const char *title, const char *subtitle, const char *action, const char *keywords);
void lc_add_bang(Core *core, const char *triggers, const char *name, const char *url, uint32_t rank);
void lc_finish_loading(Core *core);
void lc_record_launch(Core *core, const char *action);
// Launch history as "action\tcount\tlast\n" lines; free the export with lc_free_string.
// Records that the typed query led to the action (learned abbreviations, e.g. "sf" → Safari).
// Typing exactly `alias` ranks `action` first (Settings → Commands).
void lc_set_alias(Core *core, const char *alias, const char *action);
void lc_clear_aliases(Core *core);
void lc_set_hidden(Core *core, const char *actions); // newline-separated
void lc_record_choice(Core *core, const char *query, const char *action);
char *lc_export_frecency(const Core *core);
void lc_import_frecency(Core *core, const char *text);
char *lc_query(const Core *core, const char *query, uint32_t limit);
void lc_free_string(char *ptr);

// Exchange rates for currency conversion. `rates` is "USD=1.0812;CAD=1.4731;...", each the
// amount of that currency per one `base` (ECB: base "EUR"); `date` is shown in results
// ("2026-09-30"). Replaces earlier rates; an empty `rates` unloads them. Without rates,
// currency queries give no hits and unit conversion still works.
void lc_set_rates(Core *core, const char *base, const char *date, const char *rates);
// Target for money queries with no explicit target ("$100"), as an ISO code. Default "CAD".
void lc_set_default_currency(Core *core, const char *code);
// Opt-in: non-zero makes calculator rows read and write a decimal comma ("1,5 + 2" -> "3,5"). Off by default.
void lc_set_decimal_comma(Core *core, uint8_t on);
