// C ABI of the Rust spike core (core/src/lib.rs).
#include <stdint.h>

typedef struct Core Core;

Core *lc_new(void);
void lc_add_item(Core *core, uint8_t kind, const char *title, const char *subtitle, const char *action, const char *keywords);
void lc_add_bang(Core *core, const char *triggers, const char *name, const char *url, uint32_t rank);
void lc_finish_loading(Core *core);
void lc_record_launch(Core *core, const char *action);
char *lc_query(const Core *core, const char *query, uint32_t limit);
void lc_free_string(char *ptr);
