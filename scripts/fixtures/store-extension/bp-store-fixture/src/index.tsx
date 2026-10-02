import { Detail, getPreferenceValues } from "@raycast/api";

export default function Command() {
  const { greeting } = getPreferenceValues<{ greeting: string }>();
  return <Detail markdown={`# ${greeting} from the Store fixture`} />;
}
