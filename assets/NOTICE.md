# Third-party data notices

## Spelling dictionary

The `en_GB-ise.dic` and `en_GB-ise.aff` Hunspell dictionary files are generated from SCOWL (Spell Checker Oriented Word Lists) by Kevin Atkinson, from wordlist.aspell.net (https://github.com/en-wl/wordlist), release 2026.02.25. They are used under the SCOWL licence, which is permissive and requires that the copyright and licence notice are kept with the data. See the SCOWL repository for the full copyright and licence text.

## Word frequencies and n-grams

`freq_en_GB.txt` and `ngram.bin` (the word n-gram model, built from the sentences of the same corpus) is derived from word and sentence data of the Leipzig Corpora Collection, corpus `eng-uk_web-public_2018_1M`, licensed under Creative Commons Attribution 4.0 International (CC BY 4.0, https://creativecommons.org/licenses/by/4.0/). The data has been filtered (to words valid in en_GB-ise), aggregated by lower-case form and truncated. Citation:

D. Goldhahn, T. Eckart and U. Quasthoff (2012): Building Large Monolingual Dictionaries at the Leipzig Corpora Collection: From 100 to 200 Languages. In: Proceedings of the 8th International Language Resources and Evaluation Conference (LREC 2012).

## Spanish spelling dictionary and word frequencies (D220)

The `es_ES.dic` and `es_ES.aff` Hunspell dictionary files are the "Diccionario para corrección ortográfica en español" (RLA-ES project, https://github.com/sbosio/rla-es), version 2.8, as packaged in the npm package `dictionary-es` 4.0.0 by Titus Wormer (https://github.com/wooorm/dictionaries). They are used under your choice of the GNU GPL 3.0, GNU LGPL 3.0 or Mozilla Public License 1.1, as their licence offers; this program uses them under the MPL 1.1, unmodified. The source is available from the projects named above.

`freq_es.txt` is derived from word data of the Leipzig Corpora Collection, corpus `spa_news_2023_1M`, licensed under Creative Commons Attribution 4.0 International (CC BY 4.0, https://creativecommons.org/licenses/by/4.0/). The data has been filtered (to words valid in es_ES), aggregated by lower-case form and truncated. Citation: as above (Goldhahn, Eckart and Quasthoff, 2012).

## Language packs (D235)

Other languages are not part of this program's files: each is a separate download, made only when the user adds the language in Settings, from this project's "languages-1" GitHub release. Each pack holds a Hunspell dictionary from the wooorm/dictionaries npm packages, unmodified and under its own licence, and a word-frequency list derived from a Leipzig Corpora Collection corpus (CC BY 4.0, citation as above). Each pack's `LICENSE.txt` names both and carries the dictionary's licence text.

