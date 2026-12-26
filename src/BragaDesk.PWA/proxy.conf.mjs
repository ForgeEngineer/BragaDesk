// The browser only ever talks to https://localhost:4200; the dev server passes /api on to the API.
export default {
  '/api': { target: process.env.BD_API_URL ?? 'http://localhost:5044', secure: false },
};
