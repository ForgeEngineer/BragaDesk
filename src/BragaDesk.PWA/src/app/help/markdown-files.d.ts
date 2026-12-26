/** The help is written in Markdown files; angular.json gives them to the app as text. */
declare module '*.md' {
  const text: string;
  export default text;
}
