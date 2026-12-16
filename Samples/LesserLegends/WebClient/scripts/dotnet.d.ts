/** A .NET object the page calls back (DotNetObjectReference), as Blazor passes it to a script. */
export interface DotNetRef {
  invokeMethodAsync<T = unknown>(method: string, ...args: unknown[]): Promise<T>;
}
