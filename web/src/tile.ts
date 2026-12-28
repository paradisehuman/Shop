/**
 * Which of the five backgrounds in styles.css a product has. It comes from the title, so a product looks the same on
 * every page.
 */
export function tileOf(title: string) {
  let hash = 0
  for (let i = 0; i < title.length; i++) hash = (hash * 3 + title.charCodeAt(i)) % 1_000_003
  return hash % 5
}
