// Pure logic: no DOM, no network. Loaded by the browser and by the Node tests.
(function (root, factory) {
    if (typeof module === 'object' && module.exports) {
        module.exports = factory();
    } else {
        root.SubtitlesOnTheFlyCore = factory();
    }
}(typeof self === 'undefined' ? this : self, function () {
    'use strict';

    function toSeconds(hours, minutes, seconds, fraction) {
        return Number(hours || 0) * 3600 + Number(minutes) * 60 + Number(seconds) + Number('0.' + (fraction || '0'));
    }

    function byStart(a, b) {
        return a.start - b.start;
    }

    // SubRip and WebVTT: any line with "-->" starts a cue that ends at the next blank line.
    function parseSrt(text) {
        const timing = /(?:(\d+):)?(\d{1,2}):(\d{1,2})[,.](\d{1,3})\s*-->\s*(?:(\d+):)?(\d{1,2}):(\d{1,2})[,.](\d{1,3})/;
        const cues = [];
        let cue = null;
        for (const line of text.split(/\r\n|\r|\n/)) {
            const match = timing.exec(line);
            if (match) {
                cue = {
                    start: toSeconds(match[1], match[2], match[3], match[4]),
                    end: toSeconds(match[5], match[6], match[7], match[8]),
                    lines: []
                };
                cues.push(cue);
            } else if (!line.trim()) {
                cue = null;
            } else if (cue) {
                cue.lines.push(line.trim());
            }
        }
        return cues.map(c => ({ start: c.start, end: c.end, text: c.lines.join('\n') }));
    }

    // SubStation Alpha: only timing, text and italics/bold are kept.
    function parseAss(text) {
        const cues = [];
        let columns = null;
        let inEvents = false;
        for (const line of text.split(/\r\n|\r|\n/)) {
            if (/^\s*\[/.test(line)) {
                inEvents = /^\s*\[events\]/i.test(line);
            } else if (inEvents && /^format:/i.test(line)) {
                columns = line.slice(7).split(',').map(c => c.trim().toLowerCase());
            } else if (inEvents && columns && /^dialogue:/i.test(line)) {
                const fields = line.slice(9).split(',');
                const time = name => {
                    const m = /(\d+):(\d+):(\d+)[.:](\d+)/.exec(fields[columns.indexOf(name)] || '');
                    return m ? toSeconds(m[1], m[2], m[3], m[4]) : NaN;
                };
                const body = fields.slice(columns.indexOf('text')).join(',')
                    .replace(/\{[^}]*\\([ib])([01])[^}]*\}/g, (_, tag, on) => (on === '1' ? '<' : '</') + tag + '>')
                    .replace(/\{[^}]*\}/g, '')
                    .replace(/\\[Nn]/g, '\n')
                    .replace(/\\h/g, ' ');
                cues.push({ start: time('start'), end: time('end'), text: body.trim() });
            }
        }
        return cues;
    }

    /** Parses a subtitle file into sorted cues, or returns null if the format is not supported. */
    function parseSubtitle(text, format) {
        const parsers = { srt: parseSrt, subrip: parseSrt, vtt: parseSrt, ass: parseAss, ssa: parseAss };
        const parser = parsers[format];
        if (!parser) {
            return null;
        }
        const cues = parser(text).filter(c => c.end > c.start && c.text).sort(byStart);
        return cues.length ? cues : null;
    }

    /** Gets the cues visible at a time (cues must be sorted by start). */
    function activeCues(cues, time) {
        const result = [];
        for (const cue of cues) {
            if (cue.start > time) {
                break;
            }
            if (cue.end > time) {
                result.push(cue);
            }
        }
        return result;
    }

    /** Splits cue text into { text, italic, bold } runs and drops any other markup. */
    function parseMarkup(text) {
        const runs = [];
        let italic = false;
        let bold = false;
        for (const part of text.split(/(<[^<>]*>)/)) {
            const tag = /^<(\/?)([a-z]*)[^<>]*>$/i.exec(part);
            if (tag) {
                const name = tag[2].toLowerCase();
                if (name === 'i') {
                    italic = !tag[1];
                } else if (name === 'b') {
                    bold = !tag[1];
                }
            } else if (part) {
                runs.push({ text: part.replace(/\{\\[^}]*\}/g, ''), italic, bold });
            }
        }
        return runs;
    }

    // Different names for the same kind of source share the same timing.
    const SOURCES = [
        [/\b(blu-?ray|b[dr]-?rip|bdremux|remux)\b/, 'bluray'],
        [/\b(web-?dl|web-?rip|web|amzn|nf|dsnp)\b/, 'web'],
        [/\b(hdtv|pdtv|dsr|tv-?rip)\b/, 'tv'],
        [/\b(dvd-?rip|dvd|dvd-?scr)\b/, 'dvd'],
        [/\b(cam|telesync|hdcam|hdts)\b/, 'cam']
    ];
    const EDITION = /\b(extended|unrated|uncut|theatrical|remastered|imax|directors?|proper|repack)\b/g;

    function describeRelease(name) {
        const clean = name.toLowerCase()
            .replace(/^.*[\\/]/, '')
            .replace(/\.(mkv|mp4|avi|m4v|mov|wmv|mpg|ts|srt|ass|ssa|vtt|sub)$/, '');
        const spaced = clean.replace(/[._[\]()+]/g, ' ');
        const source = SOURCES.find(([ pattern ]) => pattern.test(spaced));
        const episode = /\bs(\d{1,2})\s?e(\d{1,3})\b/.exec(spaced) || /\b(\d{1,2})x(\d{2,3})\b/.exec(spaced);
        return {
            source: source ? source[1] : null,
            resolution: (/\b(480|576|720|1080|2160)[pi]\b/.exec(spaced) || [])[1] || null,
            editions: spaced.match(EDITION) || [],
            episode: episode ? Number(episode[1]) + 'x' + Number(episode[2]) : null,
            words: new Set(spaced.split(/[\s-]+/).filter(Boolean)),
            // The release group is the last word: "...x264-GROUP" or "...x264.GROUP".
            group: spaced.split(/[\s-]+/).filter(Boolean).pop() || null
        };
    }

    /** Scores how likely a subtitle is to be in sync with a video file. Higher is better. */
    function scoreResult(result, fileName) {
        const file = describeRelease(fileName || '');
        const sub = describeRelease(result.Name || '');
        let score = 0;
        if (result.IsHashMatch) {
            score += 100;
        }
        if (file.source && sub.source) {
            score += file.source === sub.source ? 8 : -4;
        }
        if (file.resolution && file.resolution === sub.resolution) {
            score += 2;
        }
        if (file.group && sub.words.has(file.group)) {
            score += 6;
        }
        for (const edition of new Set([ ...file.editions, ...sub.editions ])) {
            score += file.editions.includes(edition) && sub.editions.includes(edition) ? 4 : -4;
        }
        if (file.episode && sub.episode && file.episode !== sub.episode) {
            score -= 50;
        }
        if (result.AiTranslated || result.MachineTranslated) {
            score -= 10;
        }
        if (result.Forced) {
            score -= 10;
        }
        // Popularity only separates otherwise similar results.
        return score + Math.min(Math.log10((result.DownloadCount || 0) + 1), 6) / 2;
    }

    function rankResults(results, fileName) {
        return results
            .map(result => ({ result, score: scoreResult(result, fileName) }))
            .sort((a, b) => b.score - a.score)
            .map(entry => entry.result);
    }

    /** Looks up a string. With values.count, uses the ".one"/".other"/... plural form. */
    function translate(strings, language, key, values) {
        let template = strings[key];
        if (values && typeof values.count === 'number') {
            const form = new Intl.PluralRules(language).select(values.count);
            template = strings[key + '.' + form] || strings[key + '.other'] || template;
        }
        return (template || key).replace(/\{(\w+)\}/g, (placeholder, name) => {
            const value = values && values[name];
            if (value === undefined) {
                return placeholder;
            }
            return typeof value === 'number' ? value.toLocaleString(language) : value;
        });
    }

    return { parseSubtitle, activeCues, parseMarkup, scoreResult, rankResults, translate };
}));
