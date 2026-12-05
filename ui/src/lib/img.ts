// Адреса картинок приходят снаружи (CDN flightsim.to), поэтому в CSS их подставляем только экранированными:
// кавычка или скобка в адресе не должна ломать значение url().
export function cssUrl(raw: string): string {
  return `url("${raw.replace(/["\\\n\r]/g, (c) => encodeURIComponent(c))}")`;
}
